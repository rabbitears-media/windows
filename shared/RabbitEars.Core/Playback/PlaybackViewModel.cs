using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Artwork;
using RabbitEars.Core.Format;
using RabbitEars.Core.Music;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Playback;

/// <summary>One row of a track menu; TrackId is null for Off and for "Only for non-English".</summary>
public sealed record TrackOption(string Key, Guid? TrackId, string Title, string? Detail, bool Selected)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Title, Detail]);
}

/// <summary>
/// What the video player and the station player share: the platform player, one playback session
/// at a time, throughput reports on the player's own clock, the quality and subtitle menus, the
/// volume, failure fallback, a session another device took or an admin stopped, and the app's
/// lifecycle. The page attaches the player before it first appears and closes it when left.
/// </summary>
public abstract partial class PlaybackViewModel : ScreenViewModel
{
    internal const string VolumeKey = "player.volume";

    /// <summary>How often a playing player reports its throughput, with its position, besides every stall.</summary>
    internal static readonly TimeSpan TelemetryInterval = TimeSpan.FromSeconds(10);

    /// <summary>A load that shows nothing within this fails its entry, as a player error does.</summary>
    internal static readonly TimeSpan StartWindow = TimeSpan.FromSeconds(30);

    /// <summary>The waits before each new try of a sidecar the player could not read: the server's first read extracts it from the whole file.</summary>
    internal static readonly TimeSpan[] SidecarRetries = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(80)];

    private readonly CancellationTokenSource closing = new();
    private IVideoPlayer? player;
    private DeviceFacts device = new(ClientName.Windows, 1920, 1080);
    private Task<DecoderSupport>? decoders;
    private Task? closed;
    private CancellationTokenSource? startWatch;
    private DateTimeOffset lastTelemetry;
    private int stalls;
    private (int Height, long Bitrate)? rung;
    // Where the stream was opened to start, until the player has moved there: it reads 0 before, and a report of that 0 would erase the resume point.
    private long? pendingStartMs;
    private bool seeking;
    // The player has played since this stream loaded: a buffering after is a stall.
    private bool rolling;
    private bool resumeAfterAdjust;
    private bool started;
    private readonly ProfileValues values;
    private bool subtitlesPicked;
    private (bool Off, Guid? TrackId) subtitles = (false, null);
    private readonly Dictionary<Uri, int> sidecarFailures = [];
    private Guid? fileId;
    private IReadOnlyList<Track> subtitleTracks = [];

    protected PlaybackViewModel(SignedIn signedIn)
    {
        SignedIn = signedIn;
        values = new ProfileValues(signedIn);
        Volume = KeptVolume(values);
        Follow(signedIn.Live.On(EventKind.Playback, Heard));
    }

    protected SignedIn SignedIn { get; }

    protected IVideoPlayer Player => player ?? throw new InvalidOperationException("Attach the player before the page appears.");

    internal PlaybackSession? Session { get; private protected set; }

    protected PlaybackStream? Stream => Session?.Stream;

    protected TimeProvider Time => SignedIn.Time;

    /// <summary>The player has closed, by the viewer or on its own; nothing plays or reports after.</summary>
    protected bool IsClosed => closed is not null;

    protected CancellationToken Closing => closing.Token;

    /// <summary>The audio track the session plays, which every track pick names again.</summary>
    protected Guid? AudioTrackId { get; set; }

    /// <summary>The subtitle track picked, which every track pick names again; null for Off and for forced only.</summary>
    protected Guid? SubtitleTrackId => subtitles.Off ? null : subtitles.TrackId;

    /// <summary>The audio track in play, which a pick of tracks always names: the viewer's pick, else the one the file plays by default.</summary>
    protected virtual Guid? PlayingAudioId => AudioTrackId;

    /// <summary>
    /// What the viewer's pick of Off or For foreign speech sends in place of a track: never or foreign,
    /// for a server that has the setting. Null before a pick, beside a track, and for any other server.
    /// </summary>
    protected SubtitleMode? PickedMode =>
        subtitlesPicked && subtitles.TrackId is null && SignedIn.Features.Has(ServerFeatures.SubtitleMode) ? subtitles.Off ? SubtitleMode.Never : SubtitleMode.Foreign : null;

    /// <summary>A pick of tracks: the audio in play with the subtitle the viewer chose, as a track or as the mode it is.</summary>
    protected TrackSelection Selection(Guid? audio) =>
        new() { AudioTrackId = audio ?? PlayingAudioId, SubtitleTrackId = SubtitleTrackId, SubtitleMode = PickedMode };

    /// <summary>"This title can’t play on this Xbox."</summary>
    protected string CannotPlay => $"This title can’t play on this {DeviceName}.";

    private string DeviceName => device.Client == ClientName.Xbox ? "Xbox" : "PC";

    [ObservableProperty]
    public partial string Title { get; protected set; } = "";

    /// <summary>The server-relative poster of what plays, for the system's media controls.</summary>
    protected string? Poster { get; set; }

    /// <summary>A station's: the system's media controls offer only Stop.</summary>
    protected virtual bool StopOnly => false;

    /// <summary>The line under the title: an episode's code and name, a video's channel, what a station has on.</summary>
    [ObservableProperty]
    public partial string? Subtitle { get; protected set; }

    [ObservableProperty]
    public partial bool IsPlaying { get; private set; }

    /// <summary>The player waits for data: a spinner over the picture.</summary>
    [ObservableProperty]
    public partial bool IsBuffering { get; private set; }

    /// <summary>A change the viewer asked for is under way: the pill reads "Adjusting…".</summary>
    [ObservableProperty]
    public partial bool Adjusting { get; private set; }

    /// <summary>Why nothing plays, as the player says it; the page shows it with Back. Error is never set.</summary>
    [ObservableProperty]
    public partial string? Failure { get; protected set; }

    /// <summary>
    /// Set as the player closes on its own because another device took its session ("Moved to
    /// Kitchen iPad") or the server's admin stopped it; the page it goes back to shows it.
    /// </summary>
    [ObservableProperty]
    public partial string? Notice { get; protected set; }

    /// <summary>"1080p · Auto · 8 Mb/s", "4K HDR · Direct play · 38 Mb/s"; "" until a stream plays.</summary>
    [ObservableProperty]
    public partial string Pill { get; private set; } = "";

    /// <summary>The pill is green: the plan's entry in play is a direct play.</summary>
    [ObservableProperty]
    public partial bool DirectPlay { get; private set; }

    /// <summary>The quality menu's heading: "Away from home", or "Playing on this Xbox".</summary>
    [ObservableProperty]
    public partial string QualityCaption { get; private set; } = "";

    /// <summary>0 to 1, kept on this device for every player.</summary>
    [ObservableProperty]
    public partial double Volume { get; set; }

    /// <summary>Silent for as long as this player shows, whatever the volume.</summary>
    [ObservableProperty]
    public partial bool Muted { get; private set; }

    /// <summary>The menu lists the file's subtitle tracks after Off and "Only for non-English"; false for a YouTube video, whose menu lists those two only.</summary>
    protected bool OffersTracks { get; set; } = true;

    /// <summary>The subtitle menu shows: a live station's stream has no subtitles.</summary>
    [ObservableProperty]
    public partial bool OffersSubtitles { get; private set; }

    public ObservableCollection<QualityOption> QualityOptions { get; } = [];

    /// <summary>
    /// Set while picture in picture holds the player with no page showing it: the player's own close calls this in
    /// place of going back, so the page in view stays.
    /// </summary>
    public Action? CloseAside { get; set; }

    /// <summary>Off, "Only for non-English", then each subtitle track of the file.</summary>
    public ObservableCollection<TrackOption> SubtitleOptions { get; } = [];

    /// <summary>The page's player, with the screen it plays on; before the page first appears.</summary>
    public void Attach(IVideoPlayer videoPlayer, DeviceFacts facts)
    {
        if (player is not null) throw new InvalidOperationException("A player is attached already.");
        player = videoPlayer;
        device = facts;
        player.Volume = Volume;
        player.PositionChanged += PositionChanged;
        player.StateChanged += StateChanged;
        player.Ended += () => Run(EndedAsync);
        player.Failed += reason => Run(() => FailAsync(reason));
        player.SubtitlesFailed += SubtitlesFailed;
        player.SkipRequested += Skipped;
        player.StopRequested += Stopped;
    }

    /// <summary>The system's media controls asked to skip ahead, or back for false.</summary>
    protected virtual void Skipped(bool forward)
    {
    }

    private void Stopped() => CloseCommand.Execute(null);

    partial void OnVolumeChanged(double value)
    {
        if (player is null) return;
        var clamped = Math.Clamp(value, 0, 1);
        player.Volume = clamped;
        Keep(values, clamped);
        MusicPlayer.Of(SignedIn)?.Volume = clamped;
    }

    /// <summary>The one volume the profile keeps on this device, for video and music alike.</summary>
    internal static double KeptVolume(ProfileValues values) =>
        double.TryParse(values.Get(VolumeKey), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 1 ? v : 1;

    internal static void Keep(ProfileValues values, double volume) => values.Set(VolumeKey, volume.ToString("R", CultureInfo.InvariantCulture));

    /// <summary>Up or Down: a tenth louder or softer.</summary>
    public void StepVolume(bool louder) => Volume = Math.Round(Math.Clamp(Volume + (louder ? 0.1 : -0.1), 0, 1), 2);

    [RelayCommand]
    private void ToggleMute()
    {
        Muted = !Muted;
        if (player is not null) player.Muted = Muted;
    }

    /// <summary>The snapshot a session starts with, for the quality asked.</summary>
    internal async Task<CapabilitySnapshot> SnapshotAsync(QualityChoice quality) =>
        Capabilities.Snapshot(await (decoders ??= Player.ProbeDecodersAsync()), device, SignedIn.Server.Endpoint.IsLocalNetwork, quality);

    /// <summary>What the viewer picked; Auto until then.</summary>
    protected QualityChoice Quality { get; private set; } = QualityChoice.Auto;

    /// <summary>Where the player is, as a report gives it: where it was opened to start until it gets there.</summary>
    protected long ReportMs => pendingStartMs ?? Player.PositionMs;

    /// <summary>Loads s into the player at its position, playing unless paused, with its sidecars.</summary>
    protected void Load(PlaybackStream s, bool paused = false)
    {
        if (IsClosed) return;
        var live = s.Live == true;
        var start = live ? 0 : s.PositionMs ?? 0;
        pendingStartMs = start > 0 ? start : null;
        started = false;
        seeking = false;
        rung = null;
        stalls = 0;
        rolling = false;
        lastTelemetry = Time.GetUtcNow();
        sidecarFailures.Clear();
        if (!subtitlesPicked) subtitles = Initial(s);
        Player.Open(new PlayerSource(SignedIn.Server.MediaUri(s.StreamUrl ?? ""), s.StreamKind == PlaybackStream_streamKind.Hls, start, live,
            s.Negotiated?.Bitrate ?? 0, s.Auto == true, Title, Subtitle, ArtworkUrl.At(Poster, 342, SignedIn.Features), StopOnly));
        ShowSubtitles();
        Track(s);
        Streamed(s);
        Refresh();
        WatchStart();
        if (!paused) Player.Play();
    }

    /// <summary>A stream was loaded, or an answer changed the one in play: the derived player reads what it needs of it.</summary>
    protected virtual void Streamed(PlaybackStream s)
    {
    }

    /// <summary>The file in play, read once per file: its subtitle tracks fill the menu.</summary>
    private void Track(PlaybackStream s)
    {
        if (s.MediaFileId == fileId) return;
        fileId = s.MediaFileId;
        subtitleTracks = [];
        FileRead(null);
        if (fileId is { } id) Run(() => ReadFileAsync(id));
    }

    /// <summary>Its tracks and chapters as the server answers them, its skip segments as the replica holds them.</summary>
    private async Task ReadFileAsync(Guid id)
    {
        var segments = SegmentsAsync(id);
        MediaFile? file;
        try
        {
            file = await SignedIn.Api.MediaFiles[id].GetAsync(cancellationToken: Closing);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return;
        }
        if (file is null || fileId != id || IsClosed) return;
        file.Segments = await segments;
        subtitleTracks = [.. (file.Tracks ?? []).Where(t => t.Kind == TrackKind.Subtitle && t.Forced != true && t.Id is not null)];
        FileRead(file);
        Refresh();
    }

    private async Task<List<MediaSegment>> SegmentsAsync(Guid id)
    {
        try
        {
            return await SignedIn.Sync.Replica.ReadAsync(db => PlayerRows.Segments(db, id));
        }
        catch (ReplicaException)
        {
            return [];
        }
    }

    /// <summary>The file in play was read; null as another starts, until it is.</summary>
    protected virtual void FileRead(MediaFile? file)
    {
    }

    /// <summary>A server answer: restart switches stream at its position, continue keeps playing with the new sidecars.</summary>
    protected void Apply(PlaybackUpdate update, bool paused)
    {
        if (IsClosed || update.Stream is not { } s) return;
        if (update.Action == PlaybackUpdate_action.Restart) Load(s, paused);
        else
        {
            ShowSubtitles();
            Track(s);
            Streamed(s);
            Refresh();
        }
    }

    /// <summary>The menus and the pill, for the stream in play.</summary>
    protected void Refresh()
    {
        if (Stream is not { } s) return;
        Pill = Playback.Quality.Pill(s, rung);
        DirectPlay = s.Entry?.Verdict == Verdict.Direct_play;
        QualityCaption = s.Away == true ? "Away from home" : $"Playing on this {DeviceName}";
        QualityOptions.Patch(Playback.Quality.Options(s, Quality, rung), o => o.Key);
        OffersSubtitles = s.Live != true;
        List<TrackOption> options =
        [
            new("off", null, "Off", null, subtitles.Off),
            new("forced", null, "For foreign speech", null, !subtitles.Off && subtitles.TrackId is null),
        ];
        options.AddRange((OffersTracks ? subtitleTracks : []).Select(t =>
        {
            var label = MediaText.TrackLabel(t);
            return new TrackOption(t.Id!.Value.ToString(), t.Id, label, null, !subtitles.Off && subtitles.TrackId == t.Id);
        }));
        SubtitleOptions.Patch(options, o => o.Key);
    }

    /// <summary>Another title plays in this player: its sidecars pick its subtitles again.</summary>
    protected void ForgetPicks()
    {
        subtitlesPicked = false;
        AudioTrackId = null;
    }

    /// <summary>
    /// The subtitle a stream starts with: the server's first full track, else the forced one, and off
    /// under Never. A file played from this device is picked by the rule of Account.subtitleMode, by
    /// the profile's languages; its audio is not read, so it counts as untagged.
    /// </summary>
    private (bool Off, Guid? TrackId) Initial(PlaybackStream s)
    {
        var sidecars = s.Sidecars ?? [];
        if (!SignedIn.Features.Has(ServerFeatures.SubtitleMode))
            return sidecars.FirstOrDefault(c => c.Forced != true)?.TrackId is { } id ? (false, id) : (false, null);
        var profile = SignedIn.Profile;
        var mode = profile.SubtitleMode ?? SubtitleMode.Foreign;
        if (s.StreamUrl?.StartsWith("file:", StringComparison.OrdinalIgnoreCase) == true)
            return SubtitlePick.Pick(mode, profile.SubtitleLanguage, profile.AudioLanguage, null,
                [.. sidecars.Select(c => new SubtitleCandidate(c.Language, c.Title, c.Forced == true))]) is { } at ? (false, sidecars[at].TrackId) : (true, null);
        return mode == SubtitleMode.Never ? (true, null) : sidecars.FirstOrDefault(c => c.Forced != true)?.TrackId is { } full ? (false, full) : (false, null);
    }

    private void ShowSubtitles()
    {
        var sidecars = Stream?.Sidecars ?? [];
        // For foreign speech shows what the server's rule left: its full track, else the forced one.
        var shown = subtitles switch
        {
            { Off: true } => null,
            { TrackId: { } id } => sidecars.FirstOrDefault(c => c.TrackId == id),
            _ when SignedIn.Features.Has(ServerFeatures.SubtitleMode) => sidecars.FirstOrDefault(c => c.Forced != true) ?? sidecars.FirstOrDefault(c => c.Forced == true),
            _ => sidecars.FirstOrDefault(c => c.Forced == true),
        };
        Player.ShowSubtitles(shown?.Url is { } url ? SignedIn.Server.MediaUri(url) : null);
    }

    private void SubtitlesFailed(Uri sidecar)
    {
        var tries = sidecarFailures.GetValueOrDefault(sidecar);
        if (tries >= SidecarRetries.Length) return;
        sidecarFailures[sidecar] = tries + 1;
        var stream = Stream;
        Run(async () =>
        {
            await Task.Delay(SidecarRetries[tries], Time, Closing);
            if (Stream == stream) ShowSubtitles();
        });
    }

    [RelayCommand]
    private async Task SelectQualityAsync(QualityOption option)
    {
        if (option.Blocked || Stream is not { } s || Session is not { } session || option.Choice == Playback.Quality.Effective(s, Quality)) return;
        Quality = option.Choice;
        Refresh();
        await AdjustAsync(paused => session.NetworkAsync(Capabilities.Network(SignedIn.Server.Endpoint.IsLocalNetwork, option.Choice), ReportMs, paused));
    }

    [RelayCommand]
    private async Task SelectSubtitlesAsync(TrackOption option)
    {
        var choice = (option.Key == "off", option.TrackId);
        if (choice == subtitles || Session is not { } session) return;
        var was = subtitles;
        subtitles = choice;
        subtitlesPicked = true;
        ShowSubtitles();
        Refresh();
        var selection = Selection(null);
        if (!await AdjustAsync(paused => session.TracksAsync(selection, ReportMs, paused)) && subtitles == choice)
        {
            // The choice before stands again, unless a later pick has replaced this one.
            subtitles = was;
            ShowSubtitles();
            Refresh();
        }
    }

    /// <summary>C: the subtitle menu's choice after the one shown, round again.</summary>
    [RelayCommand]
    private Task NextSubtitlesAsync()
    {
        if (!OffersSubtitles || SubtitleOptions.Count == 0) return Task.CompletedTask;
        var at = SubtitleOptions.ToList().FindIndex(o => o.Selected);
        return SelectSubtitlesAsync(SubtitleOptions[(at + 1) % SubtitleOptions.Count]);
    }

    /// <summary>
    /// Sends a change the viewer asked for with the player held still, applies the answer and plays
    /// on as it was; false when the server refused it.
    /// </summary>
    protected async Task<bool> AdjustAsync(Func<bool, Task<PlaybackUpdate?>> send)
    {
        if (IsClosed) return false;
        var playing = Player.State is PlayerState.Playing or PlayerState.Buffering || (Adjusting && resumeAfterAdjust);
        Adjusting = true;
        resumeAfterAdjust = playing;
        Player.Pause();
        var ok = true;
        try
        {
            if (await send(!playing) is { } update) Apply(update, !playing);
        }
        catch (SessionEnded e)
        {
            CloseWith(e.Message);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ok = false;
        }
        Adjusting = false;
        if (playing && !IsClosed) Player.Play();
        return ok;
    }

    private void PositionChanged(long ms)
    {
        if (IsClosed) return;
        if (pendingStartMs is { } start)
        {
            if (ms == 0 && start > 0) return;
            pendingStartMs = null;
        }
        Moved(ms);
        if (Player.State == PlayerState.Playing && !Adjusting && Time.GetUtcNow() - lastTelemetry >= TelemetryInterval) Run(TelemetryAsync);
    }

    /// <summary>The player's clock moved to ms: what shows time follows it.</summary>
    protected abstract void Moved(long ms);

    private void StateChanged(PlayerState state)
    {
        if (IsClosed) return;
        IsPlaying = state == PlayerState.Playing;
        IsBuffering = state is PlayerState.Buffering or PlayerState.Opening;
        if (state is PlayerState.Playing or PlayerState.Paused)
        {
            seeking = false;
            if (!started)
            {
                started = true;
                startWatch?.Cancel();
            }
        }
        if (state == PlayerState.Buffering && rolling && !seeking && !Adjusting) Run(StalledAsync);
        if (state == PlayerState.Playing) rolling = true;
        StateMoved(state);
    }

    /// <summary>The player's state changed: a pause is reported, and playing on after one.</summary>
    protected virtual void StateMoved(PlayerState state)
    {
    }

    /// <summary>The viewer's or a controller's seek: the player reads it before reporting.</summary>
    protected void SeekPlayer(long ms)
    {
        seeking = true;
        pendingStartMs = null;
        Player.Seek(Math.Max(0, ms));
    }

    private async Task StalledAsync()
    {
        if (Session is not { } session) return;
        stalls++;
        try
        {
            await session.StallAsync(ReportMs);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Telemetry; playback carries on.
        }
        await TelemetryAsync();
    }

    /// <summary>Throughput with the position; a restart answer, as Auto's floor rung, plays the new stream.</summary>
    private async Task TelemetryAsync()
    {
        if (Session is not { } session || Stream is null || IsClosed) return;
        lastTelemetry = Time.GetUtcNow();
        var t = Player.Telemetry();
        if (t.RungHeight is { } height && t.RungBitrate is { } bitrate && rung != (height, bitrate))
        {
            rung = (height, bitrate);
            Refresh();
        }
        try
        {
            var update = await session.ThroughputAsync(new ThroughputTelemetry
            {
                MeasuredBitrate = Math.Max(0, t.MeasuredBitrate),
                BufferMs = Math.Max(0, t.BufferMs),
                StallCount = stalls,
                RungHeight = t.RungHeight is > 0 ? t.RungHeight : null,
                RungBitrate = t.RungBitrate is > 0 ? t.RungBitrate : null,
                PositionMs = Math.Max(0, ReportMs),
            });
            if (update.Action == PlaybackUpdate_action.Restart && !Adjusting && session == Session)
                await AdjustAsync(_ => Task.FromResult<PlaybackUpdate?>(update));
        }
        catch (ApiFailure f) when (f.NotFound && session == Session)
        {
            // The session ended unheard: it starts again here, unless another device took it or the admin stopped it.
            await AdjustAsync(paused => session.ResumeAsync(ReportMs, paused));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Telemetry; playback carries on.
        }
    }

    private void WatchStart()
    {
        startWatch?.Cancel();
        var watch = startWatch = new CancellationTokenSource();
        var session = Session;
        Run(async () =>
        {
            await Task.Delay(StartWindow, Time, watch.Token);
            if (!started && session == Session) await FailAsync($"Playback did not start within {(int)StartWindow.TotalSeconds} s");
        });
    }

    /// <summary>The player refused the stream: the entry is marked bad and the next one plays.</summary>
    private async Task FailAsync(string reason)
    {
        if (IsClosed || Adjusting || Session is not { } session) return;
        startWatch?.Cancel();
        Adjusting = true;
        try
        {
            if (await session.FailedAsync(ReportMs, reason) is { } update) Apply(update, false);
            else await NothingLeftAsync();
        }
        catch (SessionEnded e)
        {
            CloseWith(e.Message);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Stop(e is ApiFailure { Status: 409 } ? CannotPlay : Describe(e));
        }
        finally
        {
            Adjusting = false;
        }
    }

    /// <summary>The plan has no entry left that this device can play.</summary>
    protected virtual Task NothingLeftAsync()
    {
        Stop(CannotPlay);
        return Task.CompletedTask;
    }

    /// <summary>Stops the picture and says why; the session stays for the close to end.</summary>
    protected void Stop(string failure)
    {
        startWatch?.Cancel();
        Failure = failure;
        if (player is not null) Player.Pause();
    }

    /// <summary>The stream played to its end.</summary>
    protected abstract Task EndedAsync();

    private void Heard(Event e)
    {
        if (IsClosed || Session is not { } session || e.SessionId is null || e.SessionId != session.Stream?.SessionId || session.Ending) return;
        if (e.Change is not ("moved" or "ended")) return;
        var moved = e.Change == "moved";
        Run(async () =>
        {
            var notice = await session.NoticeAsync() ?? (moved ? "Moved to another device" : null);
            if (notice is not null && session == Session && !session.Ending) CloseWith(notice);
        });
    }

    /// <summary>The server ended the session without this player: it closes and says why.</summary>
    protected void CloseWith(string notice)
    {
        if (IsClosed) return;
        Notice = notice;
        closed = Task.CompletedTask;
        Shutdown();
        GoBack();
    }

    /// <summary>The player is done: its page goes back, or picture in picture ends.</summary>
    protected void GoBack() => (CloseAside ?? SignedIn.Navigator.Back)();

    /// <summary>The app goes to the background or is suspended: the player pauses, and nothing polls until it resumes.</summary>
    public virtual void Suspend()
    {
        if (IsClosed || player is null) return;
        if (Player.State is PlayerState.Playing or PlayerState.Buffering) Player.Pause();
    }

    /// <summary>The app is back in the foreground.</summary>
    public virtual void Resume()
    {
    }

    /// <summary>Back: ends the session and leaves the player.</summary>
    [RelayCommand]
    private async Task CloseAsync()
    {
        await LeaveAsync();
        GoBack();
    }

    /// <summary>
    /// Ends the session where the player stands and unloads it; the page calls it when it is left
    /// any way but Back. Every call waits for the one end.
    /// </summary>
    public Task LeaveAsync() => closed ??= Leave();

    private async Task Leave()
    {
        var ms = player is null ? (long?)null : FinalMs();
        Shutdown();
        if (Session is not { } session) return;
        try
        {
            await session.EndAsync(ms);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The server ends a session nobody reports on after 30 minutes.
        }
    }

    /// <summary>Where the session ends: the position, or the length once played to the end.</summary>
    protected virtual long? FinalMs() => Stream is null ? null : ReportMs;

    protected virtual void Shutdown()
    {
        closing.Cancel();
        startWatch?.Cancel();
        if (player is null) return;
        player.PositionChanged -= PositionChanged;
        player.StateChanged -= StateChanged;
        player.SubtitlesFailed -= SubtitlesFailed;
        player.SkipRequested -= Skipped;
        player.StopRequested -= Stopped;
        player.Close();
        IsPlaying = false;
        IsBuffering = false;
    }

    public override void Dispose()
    {
        _ = LeaveAsync();
        base.Dispose();
    }

    /// <summary>Runs work begun by a player event or a timer, which no caller awaits.</summary>
    protected static async void Run(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
        }
    }
}
