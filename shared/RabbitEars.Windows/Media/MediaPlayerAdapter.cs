using System.Runtime.InteropServices.WindowsRuntime;
using RabbitEars.Core.Playback;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.Streaming.Adaptive;
using Windows.Storage.Streams;

namespace RabbitEars.Windows.Media;

/// <summary>
/// The platform player behind both players: a Windows.Media.Playback.MediaPlayer, which a page shows
/// with MediaPlayerElement.SetMediaPlayer(adapter.MediaPlayer). HLS plays through
/// AdaptiveMediaSource, a whole file through MediaSource; WebVTT and SRT sidecars are
/// TimedTextSources the platform draws. The system's media controls are the player's command
/// manager's, except a station's, which offers Stop alone and is driven here. Create it on the UI
/// thread: every event is raised there.
/// </summary>
public sealed class MediaPlayerAdapter : IVideoPlayer, IDisposable
{
    // The player's own PositionChanged reports seeks; while playing the position is read this often.
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);
    private static Task<DecoderSupport>? decoders;

    private readonly SynchronizationContext ui;
    private readonly Func<string, CancellationToken, Task<byte[]>>? artwork;
    private readonly Timer ticker;
    private readonly Dictionary<Uri, TimedTextSource> sidecars = [];
    private readonly HashSet<TimedMetadataTrack> shown = [];
    private int generation;
    private bool playWanted;
    private MediaPlaybackItem? item;
    private AdaptiveMediaSource? adaptive;
    private Uri? sidecarShown;
    private (int Index, int Count)? audio;
    private bool stopOnly;

    // Where the source was opened to start, until the opened player is sent there.
    private long? startAt;

    /// <param name="artwork">Fetches a server-relative poster's bytes with the device's token, as ServerConnection.GetBytesAsync does.</param>
    public MediaPlayerAdapter(Func<string, CancellationToken, Task<byte[]>>? artwork = null)
    {
        ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Create the adapter on the UI thread.");
        this.artwork = artwork;
        ticker = new Timer(_ => Post(() => PositionChanged?.Invoke(PositionMs)));
        MediaPlayer = new MediaPlayer { AutoPlay = false, AudioCategory = MediaPlayerAudioCategory.Movie };
        MediaPlayer.PlaybackSession.PlaybackStateChanged += (session, _) => Post(() => Moved(Map(session.PlaybackState)));
        MediaPlayer.PlaybackSession.PositionChanged += (_, _) => Post(() => PositionChanged?.Invoke(PositionMs));
        MediaPlayer.MediaOpened += (_, _) => Post(StartWhereAsked);
        MediaPlayer.MediaEnded += (_, _) => Current(() => Ended?.Invoke());
        MediaPlayer.MediaFailed += (_, e) => Current(() => Failed?.Invoke($"{e.Error}: {e.ErrorMessage} (0x{e.ExtendedErrorCode?.HResult:X8})"));
        MediaPlayer.CommandManager.FastForwardReceived += (_, e) =>
        {
            e.Handled = true;
            Post(() => SkipRequested?.Invoke(true));
        };
        MediaPlayer.CommandManager.RewindReceived += (_, e) =>
        {
            e.Handled = true;
            Post(() => SkipRequested?.Invoke(false));
        };
        MediaPlayer.SystemMediaTransportControls.ButtonPressed += (_, e) =>
        {
            if (stopOnly && e.Button == SystemMediaTransportControlsButton.Stop) Post(() => StopRequested?.Invoke());
        };
    }

    /// <summary>What the page's MediaPlayerElement shows, through SetMediaPlayer.</summary>
    public MediaPlayer MediaPlayer { get; }

    public PlayerState State { get; private set; }

    public long PositionMs => startAt ?? (long)MediaPlayer.PlaybackSession.Position.TotalMilliseconds;

    public long? DurationMs => MediaPlayer.PlaybackSession.NaturalDuration is { Ticks: > 0 } d && d != TimeSpan.MaxValue ? (long)d.TotalMilliseconds : null;

    public double Volume
    {
        get => MediaPlayer.Volume;
        set => MediaPlayer.Volume = value;
    }

    public bool Muted
    {
        get => MediaPlayer.IsMuted;
        set => MediaPlayer.IsMuted = value;
    }

    public event Action<long>? PositionChanged;

    public event Action<PlayerState>? StateChanged;

    public event Action? Ended;

    public event Action<string>? Failed;

    public event Action<Uri>? SubtitlesFailed;

    public event Action<bool>? SkipRequested;

    public event Action? StopRequested;

    /// <summary>The decoders this device has, asked once for the app's life.</summary>
    public Task<DecoderSupport> ProbeDecodersAsync() => decoders ??= ProbeAsync();

    /// <summary>The decoders this device has beyond H.264, AAC and MP3, as a play request declares them.</summary>
    public static async Task<DecoderSupport> ProbeAsync()
    {
        var query = new CodecQuery();
        async Task<bool> Has(CodecKind kind, string subtype) => (await query.FindAllAsync(kind, CodecCategory.Decoder, subtype)).Count > 0;
        return new DecoderSupport(
            await Has(CodecKind.Video, CodecSubtypes.VideoFormatHevc),
            await Has(CodecKind.Audio, CodecSubtypes.AudioFormatDolbyAC3),
            await Has(CodecKind.Audio, CodecSubtypes.AudioFormatDolbyDDPlus),
            await Has(CodecKind.Audio, CodecSubtypes.AudioFormatOpus),
            await Has(CodecKind.Audio, CodecSubtypes.AudioFormatFlac));
    }

    public void Open(PlayerSource source)
    {
        Unload();
        var mine = generation;
        Moved(PlayerState.Opening);
        _ = OpenAsync(source, mine);
    }

    private async Task OpenAsync(PlayerSource source, int mine)
    {
        MediaSource media;
        if (source.Hls)
        {
            var created = await AdaptiveMediaSource.CreateFromUriAsync(source.Url);
            if (mine != generation) return;
            if (created.Status != AdaptiveMediaSourceCreationStatus.Success)
            {
                Failed?.Invoke($"AdaptiveMediaSource {created.Status} (0x{created.ExtendedError?.HResult:X8})");
                return;
            }
            adaptive = created.MediaSource;
            Pin(adaptive, source);
            media = MediaSource.CreateFromAdaptiveMediaSource(adaptive);
        }
        else media = MediaSource.CreateFromUri(source.Url);
        // Never MediaPlaybackItem's start time: it makes a clip, whose positions and length count from there.
        item = new MediaPlaybackItem(media);
        startAt = source.StartMs > 0 ? source.StartMs : null;
        var display = item.GetDisplayProperties();
        display.Type = MediaPlaybackType.Video;
        display.VideoProperties.Title = source.Title;
        display.VideoProperties.Subtitle = source.Subtitle ?? "";
        item.ApplyDisplayProperties(display);
        item.AudioTracksChanged += (_, _) => Post(PickAudio);
        item.TimedMetadataTracksChanged += (_, _) => Post(PresentSubtitles);
        var commands = MediaPlayer.CommandManager;
        var rule = source.Live ? MediaCommandEnablingRule.Never : MediaCommandEnablingRule.Auto;
        commands.PauseBehavior.EnablingRule = rule;
        commands.PositionBehavior.EnablingRule = rule;
        commands.FastForwardBehavior.EnablingRule = commands.RewindBehavior.EnablingRule =
            source.Live ? MediaCommandEnablingRule.Never : MediaCommandEnablingRule.Always;
        stopOnly = source.StopOnly;
        commands.IsEnabled = !stopOnly;
        if (stopOnly) ShowStopOnly(source);
        if (source.Artwork is { } url && artwork is not null) _ = ShowArtworkAsync(artwork, url, mine);
        if (sidecarShown is { } sidecar) AddSidecar(sidecar);
        MediaPlayer.Source = item;
        if (playWanted) MediaPlayer.Play();
    }

    /// <summary>A station's media controls, which the command manager cannot give: Stop alone, beside what plays.</summary>
    private void ShowStopOnly(PlayerSource source)
    {
        var controls = MediaPlayer.SystemMediaTransportControls;
        controls.IsEnabled = controls.IsStopEnabled = true;
        controls.IsPlayEnabled = controls.IsPauseEnabled = controls.IsNextEnabled = controls.IsPreviousEnabled = false;
        var display = controls.DisplayUpdater;
        display.Type = MediaPlaybackType.Video;
        display.VideoProperties.Title = source.Title;
        display.VideoProperties.Subtitle = source.Subtitle ?? "";
        display.Update();
        controls.PlaybackStatus = Status(State);
    }

    private async Task ShowArtworkAsync(Func<string, CancellationToken, Task<byte[]>> fetch, string url, int mine)
    {
        try
        {
            var bytes = await fetch(url, CancellationToken.None);
            var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            if (mine != generation || item is null) return;
            var thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
            var display = item.GetDisplayProperties();
            display.Thumbnail = thumbnail;
            item.ApplyDisplayProperties(display);
            if (!stopOnly) return;
            var updater = MediaPlayer.SystemMediaTransportControls.DisplayUpdater;
            updater.Thumbnail = thumbnail;
            updater.Update();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Without art the controls still show the title.
        }
    }

    /// <summary>
    /// The server runs one encoder per session, and a request for another variant takes it over: the
    /// player starts on the negotiated variant, not a probe of the lowest, and stays there unless the
    /// session is Auto.
    /// </summary>
    private static void Pin(AdaptiveMediaSource source, PlayerSource wanted)
    {
        if (source.AvailableBitrates.Count == 0) return;
        var nearest = source.AvailableBitrates.MinBy(b => Math.Abs((long)b - wanted.Bitrate));
        source.InitialBitrate = nearest;
        if (wanted.Adaptive) return;
        source.DesiredMinBitrate = nearest;
        source.DesiredMaxBitrate = nearest;
    }

    public void Close()
    {
        Unload();
        Moved(PlayerState.Idle);
    }

    private void Unload()
    {
        generation++;
        playWanted = false;
        startAt = null;
        ticker.Change(Timeout.Infinite, Timeout.Infinite);
        MediaPlayer.Source = null;
        item = null;
        adaptive = null;
        audio = null;
        sidecars.Clear();
        shown.Clear();
    }

    public void Play()
    {
        playWanted = true;
        if (item is not null) MediaPlayer.Play();
    }

    public void Pause()
    {
        playWanted = false;
        if (item is not null) MediaPlayer.Pause();
    }

    public void Seek(long ms)
    {
        if (startAt is not null) startAt = ms;
        else MediaPlayer.PlaybackSession.Position = TimeSpan.FromMilliseconds(ms);
    }

    private void StartWhereAsked()
    {
        if (startAt is not { } ms) return;
        startAt = null;
        MediaPlayer.PlaybackSession.Position = TimeSpan.FromMilliseconds(ms);
    }

    /// <summary>A whole file lists its audio in stream order; a list of another length is not trusted by place.</summary>
    public void SelectAudio(int index, int count)
    {
        audio = (index, count);
        PickAudio();
    }

    private void PickAudio()
    {
        if (item is null || audio is not { } pick || item.AudioTracks.Count != pick.Count || item.AudioTracks.SelectedIndex == pick.Index) return;
        item.AudioTracks.SelectedIndex = pick.Index;
    }

    public void ShowSubtitles(Uri? sidecar)
    {
        sidecarShown = sidecar;
        if (sidecar is not null && item is not null && !sidecars.ContainsKey(sidecar)) AddSidecar(sidecar);
        PresentSubtitles();
    }

    private void AddSidecar(Uri url)
    {
        var source = TimedTextSource.CreateFromUri(url);
        var mine = generation;
        source.Resolved += (_, e) => Post(() =>
        {
            if (mine != generation) return;
            if (e.Error is not null)
            {
                // Left in the item, inert: a new try adds a new source.
                sidecars.Remove(url);
                SubtitlesFailed?.Invoke(url);
                return;
            }
            if (sidecarShown == url) shown.UnionWith(e.Tracks);
            PresentSubtitles();
        });
        sidecars[url] = source;
        item!.Source.ExternalTimedTextSources.Add(source);
    }

    /// <summary>The platform draws the shown sidecar's track alone; a track inside the stream stays off.</summary>
    private void PresentSubtitles()
    {
        if (item is null) return;
        var tracks = item.TimedMetadataTracks;
        for (var i = 0; i < tracks.Count; i++)
        {
            var mode = shown.Contains(tracks[i]) ? TimedMetadataTrackPresentationMode.PlatformPresented : TimedMetadataTrackPresentationMode.Disabled;
            if (tracks.GetPresentationMode((uint)i) != mode) tracks.SetPresentationMode((uint)i, mode);
        }
    }

    public PlayerTelemetry Telemetry()
    {
        var session = MediaPlayer.PlaybackSession;
        var position = session.Position;
        var buffered = session.GetBufferedRanges().FirstOrDefault(r => r.Start <= position && position <= r.End);
        var ahead = buffered.End > position ? (long)(buffered.End - position).TotalMilliseconds : 0;
        return adaptive is null
            ? new PlayerTelemetry(0, ahead, null, null)
            : new PlayerTelemetry((long)adaptive.InboundBitsPerSecond, ahead, (int)session.NaturalVideoHeight, adaptive.CurrentPlaybackBitrate);
    }

    private void Moved(PlayerState state)
    {
        if (state == PlayerState.Playing) ticker.Change(Tick, Tick);
        else ticker.Change(Timeout.Infinite, Timeout.Infinite);
        if (state == State) return;
        State = state;
        if (stopOnly) MediaPlayer.SystemMediaTransportControls.PlaybackStatus = Status(state);
        StateChanged?.Invoke(state);
    }

    private static MediaPlaybackStatus Status(PlayerState state) => state switch
    {
        PlayerState.Playing => MediaPlaybackStatus.Playing,
        PlayerState.Paused => MediaPlaybackStatus.Paused,
        PlayerState.Idle => MediaPlaybackStatus.Stopped,
        _ => MediaPlaybackStatus.Changing,
    };

    private static PlayerState Map(MediaPlaybackState state) => state switch
    {
        MediaPlaybackState.Opening => PlayerState.Opening,
        MediaPlaybackState.Buffering => PlayerState.Buffering,
        MediaPlaybackState.Playing => PlayerState.Playing,
        MediaPlaybackState.Paused => PlayerState.Paused,
        _ => PlayerState.Idle,
    };

    private void Post(Action action) => ui.Post(_ => action(), null);

    /// <summary>Posts what the source in play raised, dropped if another has been opened since.</summary>
    private void Current(Action action)
    {
        var mine = generation;
        Post(() =>
        {
            if (mine == generation) action();
        });
    }

    public void Dispose()
    {
        ticker.Dispose();
        Unload();
        MediaPlayer.Dispose();
    }
}
