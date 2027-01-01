using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Api.WatchTogether.Item;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Together;

namespace RabbitEars.Core.Playback;

/// <summary>What plays after the title in play: the request that plays it, the card's title, its place in a playlist or collection, and whether it is an episode.</summary>
internal sealed record Following(PlayRequest Request, string Title, string? Line, bool Episode = false);

/// <summary>
/// The video player of a movie, episode or YouTube video: resume or start over, a session on
/// another device offered with Move here or Watch Together, joining the Watch Together another
/// device opens from this player's session, position reports, the audio, subtitle and quality menus,
/// Skip Intro and Skip Credits, chapters and seek previews, and Next and Up next through a
/// playlist, collection, shuffle or show, all in this one player.
/// </summary>
public sealed partial class PlayerViewModel : PlaybackViewModel, ISyncPlayer
{
    internal const int CountdownSeconds = 10;

    /// <summary>How far short of the file's end a credits skip lands in a Watch together, so each member reaches its end itself.</summary>
    internal const long TogetherEndMs = 1000;

    /// <summary>A pause this long may have outlived the session: playing on reports first, and starts a new one if it has.</summary>
    internal static readonly TimeSpan LongPause = TimeSpan.FromMinutes(20);

    private PlayRequest request;
    private Api.Models.PlaybackSession? elsewhere;
    private MediaFile? file;
    private IReadOnlyList<Track> audioTracks = [];
    private Chapters chapters = Chapters.None;
    private SegmentSkips? skips;
    private MediaSegment? segment;
    private long? fileMs;
    private long? runtimeMs;
    private Following? following;
    private Following? upNext;
    private CancellationTokenSource? countdown;
    private PlayerState lastState;
    private DateTimeOffset? pausedAt;
    // Played to its end, or past it to the next title: the session has ended at its length.
    private bool over;
    private double? scrubbing;

    public PlayerViewModel(SignedIn signedIn, PlayerRoute route) : base(signedIn)
    {
        request = route.Request;
        AudioTrackId = request.AudioTrackId;
        if (request.WatchTogetherId is { } id) Together = new WatchTogetherSync(signedIn, id, this);
        Follow(signedIn.Live.On(EventKind.Watch_together, Asked));
    }

    /// <summary>
    /// The Watch together this plays in, which the viewer's play, pause and seek go to; null outside
    /// one. Nothing follows the title in one, and auto skips show the Skip control instead.
    /// </summary>
    [ObservableProperty]
    public partial WatchTogetherSync? Together { get; private set; }

    /// <summary>"Playing on Kitchen iPad at 12:34": the profile plays this title on another device; Move here, Watch Together or Cancel (CloseCommand).</summary>
    [ObservableProperty]
    public partial string? HandoffText { get; private set; }

    /// <summary>Seconds into the title, as the player last moved.</summary>
    [ObservableProperty]
    public partial double Position { get; private set; }

    /// <summary>The title's length in seconds: the player's once known, else the file's or the edition's runtime; 0 while unknown.</summary>
    [ObservableProperty]
    public partial double Duration { get; private set; }

    /// <summary>"12:34", "1:02:03".</summary>
    [ObservableProperty]
    public partial string PositionText { get; private set; } = "0:00";

    /// <summary>"-12:34"; "" while the length is unknown.</summary>
    [ObservableProperty]
    public partial string RemainingText { get; private set; } = "";

    /// <summary>The chapter at the playhead ("3 · Lighthouse Keeper", "Chapter 3", "Chapters" before the first); null without chapters.</summary>
    [ObservableProperty]
    public partial string? ChapterLine { get; private set; }

    /// <summary>A chapter step back goes somewhere from where the clock stands: the previous chapter's chevron is enabled.</summary>
    [ObservableProperty]
    public partial bool HasPreviousChapter { get; private set; }

    [ObservableProperty]
    public partial bool HasNextChapter { get; private set; }

    /// <summary>"Skip Intro" or "Skip Credits" while the playhead is in one; null hides the control.</summary>
    [ObservableProperty]
    public partial string? SkipLabel { get; private set; }

    /// <summary>The file has more than one audio track: the audio menu shows.</summary>
    [ObservableProperty]
    public partial bool OffersAudio { get; private set; }

    /// <summary>Something follows the title in play: Next shows.</summary>
    [ObservableProperty]
    public partial bool HasNext { get; private set; }

    /// <summary>"Next episode" when an episode follows, else "Next".</summary>
    [ObservableProperty]
    public partial string NextLabel { get; private set; } = "Next";

    /// <summary>The title has played to its end and something follows: the Up next card shows over the last frame.</summary>
    [ObservableProperty]
    public partial bool ShowsUpNext { get; private set; }

    /// <summary>"Up next: The Office · S2 E3 · The Fire".</summary>
    [ObservableProperty]
    public partial string? UpNextTitle { get; private set; }

    /// <summary>"5 of 27 in MCU Chronological"; null outside a playlist or collection.</summary>
    [ObservableProperty]
    public partial string? UpNextLine { get; private set; }

    /// <summary>"Plays in 7s" while Autoplay counts down; null otherwise.</summary>
    [ObservableProperty]
    public partial string? UpNextCountdown { get; private set; }

    /// <summary>The profile's Autoplay, which the Up next card's toggle sets.</summary>
    [ObservableProperty]
    public partial bool Autoplay { get; private set; }

    public ObservableCollection<TrackOption> AudioOptions { get; } = [];

    /// <summary>The file's chapters in start order; empty with fewer than two.</summary>
    public ObservableCollection<ChapterRow> ChapterRows { get; } = [];

    /// <summary>The stream has seek preview frames: the seek bar shows PreviewFrame over the time.</summary>
    public bool HasPreviews => Stream?.Previews is { FrameUrl.Length: > 0, IntervalMs: > 0, Count: > 0 };

    /// <summary>How far Skip back and Skip forward jump, by the profile.</summary>
    public int SkipBackSeconds => SignedIn.Profile.SkipBackSeconds ?? 10;

    public int SkipForwardSeconds => SignedIn.Profile.SkipForwardSeconds ?? 10;

    private long? DurationMs => Player.DurationMs ?? fileMs ?? runtimeMs;

    /// <summary>The frame nearest seconds, for the seek bar's preview; null without previews.</summary>
    public Uri? PreviewFrame(double seconds)
    {
        if (!HasPreviews || Stream?.Previews is not { FrameUrl: { } url, IntervalMs: { } interval, Count: { } count }) return null;
        var n = (int)Math.Clamp(Math.Round(seconds * 1000 / interval), 0, count - 1);
        return SignedIn.Server.MediaUri(url.Replace("{n}", n.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    /// <summary>The first frame after seconds, a chapter card's picture past its start; null without previews.</summary>
    public Uri? PreviewFrameAfter(double seconds) =>
        Stream?.Previews is { IntervalMs: > 0 and { } interval } ? PreviewFrame((Math.Floor(seconds * 1000 / interval) + 1) * interval / 1000) : null;

    /// <summary>The chapter at seconds, for the seek bar's preview; null without chapters.</summary>
    public string? PreviewChapter(double seconds) => chapters.Line((long)(Math.Max(0, seconds) * 1000));

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        // Polls from the start, so a hold hears this device is starting while the server prepares the stream.
        Together?.Start();
        if (request.PositionMs is null && request.WatchTogetherId is null && await ElsewhereAsync(cancel) is { } other)
        {
            elsewhere = other;
            HandoffText = $"Playing on {other.DeviceName} at {TimeText.Clock((other.PositionMs ?? 0) / 1000.0)}";
            return;
        }
        await BeginAsync(cancel);
    }

    /// <summary>The profile's session on this title on another device, as Play or Resume asks; null when none, or the server can't say.</summary>
    private async Task<Api.Models.PlaybackSession?> ElsewhereAsync(CancellationToken cancel)
    {
        try
        {
            var page = await SignedIn.Api.Playback.Sessions.GetAsync(q => q.QueryParameters.ItemId = request.ItemId, cancel);
            return page?.Items?.FirstOrDefault(s => s.ThisDevice != true && s.Id is not null);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Ends the session on the other device and plays on here from its position.</summary>
    [RelayCommand]
    private async Task MoveHereAsync()
    {
        if (elsewhere?.Id is not { } id) return;
        long? at;
        try
        {
            var moved = await SignedIn.Api.Playback.Sessions[id].Move.PostAsync(cancellationToken: Closing);
            at = moved?.PositionMs ?? elsewhere.PositionMs;
        }
        catch (ApiFailure f) when (f.Status is 404 or 409)
        {
            // It ended there already: the profile's watch state holds where.
            at = null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Failure = Describe(e);
            return;
        }
        elsewhere = null;
        HandoffText = null;
        request = request with { PositionMs = at };
        await BeginAsync(Closing);
    }

    /// <summary>Opens a Watch together from the session on the other device, which joins it from its player, and plays in it here from that session's position.</summary>
    [RelayCommand]
    private async Task WatchTogetherAsync()
    {
        if (elsewhere is not { Id: { } from } there) return;
        Guid id;
        try
        {
            var opened = await SignedIn.Api.WatchTogether.PostAsync(new WatchTogetherInput { ItemId = request.ItemId, FromSessionId = from }, cancellationToken: Closing);
            id = opened?.Id ?? throw new InvalidOperationException("The server answered no Watch Together.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Failure = Describe(e);
            return;
        }
        elsewhere = null;
        HandoffText = null;
        await PlayTogetherAsync(id, there.PositionMs);
    }

    /// <summary>Another device of the profile opened a Watch together from this player's session: this device joins it and plays for both from where it is.</summary>
    private void Asked(Event e)
    {
        if (e.Change != "opened" || e.WatchTogetherId is not { } id || Together is not null || IsClosed || over
            || Session is not { } session || e.SessionId is null || e.SessionId != session.Stream?.SessionId) return;
        Run(async () =>
        {
            try
            {
                await SignedIn.Api.WatchTogether[id].Join.PostAsync(q => q.QueryParameters.Waits = true, Closing);
                await SignedIn.Api.WatchTogether[id].State.PutAsync(new WatchTogetherStateInput { Playing = true, PositionMs = ReportMs },
                    q => q.QueryParameters.Waits = true, Closing);
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                // It plays on here alone.
                return;
            }
            if (IsClosed || over || session != Session || Together is not null) return;
            var at = ReportMs;
            over = true;
            Player.Pause();
            try
            {
                await session.EndAsync(at);
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                // The server ends a session nobody reports on after 30 minutes.
            }
            await PlayTogetherAsync(id, at);
        });
    }

    /// <summary>The title again in the Watch together id from ms, as every member plays it: its default edition, and nothing after it.</summary>
    private async Task PlayTogetherAsync(Guid id, long? ms)
    {
        Together = new WatchTogetherSync(SignedIn, id, this);
        // Auto skips show the Skip control in it.
        FileRead(file);
        Together.Start();
        await PlayAsync(new PlayRequest(request.ItemId) { PositionMs = ms, WatchTogetherId = id });
    }

    private async Task BeginAsync(CancellationToken cancel)
    {
        var current = request;
        var named = NameAsync(current, cancel);
        var session = Session = new PlaybackSession(SignedIn.Api, async (ms, c) =>
            await SignedIn.Api.Playback.Sessions.PostAsync(new PlaybackRequest
            {
                ProfileId = SignedIn.ProfileId,
                ItemId = current.ItemId,
                EditionId = current.EditionId,
                PositionMs = ms,
                PlaylistId = current.PlaylistId,
                Index = current.PlaylistId is null ? null : current.Index,
                CollectionId = current.CollectionId,
                AudioTrackId = AudioTrackId,
                SubtitleTrackId = SubtitleTrackId,
                Snapshot = await SnapshotAsync(Quality),
            }, cancellationToken: c) ?? throw new InvalidOperationException("The server answered no stream."));
        PlaybackStream stream;
        try
        {
            stream = await session.StartAsync(current.PositionMs, cancel);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Failure = e is ApiFailure { Status: 409 } ? CannotPlay : Describe(e);
            return;
        }
        await named;
        // Closed while the server was starting it: the close ends the session; it never plays.
        if (IsClosed || session != Session) return;
        // A member waits for Watch together, which starts it on the server's clock.
        Load(stream, paused: Together is not null);
        Together?.Follow();
        var next = Together is null ? await FollowingAsync(current, cancel) : null;
        if (session != Session || over) return;
        following = next;
        HasNext = next is not null;
        NextLabel = next?.Episode == true ? "Next episode" : "Next";
    }

    /// <summary>The title, the line under it and its runtime; a failure leaves them empty, as playback goes on without.</summary>
    private async Task NameAsync(PlayRequest r, CancellationToken cancel)
    {
        try
        {
            var (title, subtitle, _, runtime, poster) = await DescribeAsync(r, cancel);
            Title = title;
            Subtitle = subtitle;
            Poster = poster;
            runtimeMs = runtime;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// How the player and the Up next card name a title: an episode as its show, with "S1 E2 · Title"
    /// under it and "Show · S1 E2 · Title" on the card; a movie's edition when it has several; a
    /// video with its channel. getItem answers 404 for a YouTube video.
    /// </summary>
    private async Task<(string Title, string? Subtitle, string Card, long? RuntimeMs, string? Poster)> DescribeAsync(PlayRequest r, CancellationToken cancel)
    {
        Item? item;
        try
        {
            item = await SignedIn.Api.Items[r.ItemId].GetAsync(cancellationToken: cancel);
        }
        catch (ApiFailure f) when (f.NotFound)
        {
            var video = await SignedIn.Api.Youtube.Videos[r.ItemId].GetAsync(cancellationToken: cancel);
            return (video?.Title ?? "", video?.ChannelTitle, video?.Title ?? "", video?.DurationMs, video?.PosterUrl);
        }
        if (item is null) return ("", null, "", null, null);
        var edition = item.Editions?.FirstOrDefault(e => r.EditionId is { } id ? e.Id == id : e.IsDefault == true);
        var runtime = edition?.RuntimeMs ?? item.Metadata?.RuntimeMinutes * 60_000L;
        if (item.Kind == ItemKind.Episode)
        {
            var line = Words.Join(Titles.EpisodeCode(item), Titles.EpisodeTitle(item));
            return (item.ShowTitle ?? Titles.Title(item), line, Words.Join(item.ShowTitle, line), runtime, item.PosterUrl);
        }
        var name = item.Editions is { Count: > 1 } && r.EditionId is not null ? Words.Join(Titles.Title(item), edition?.Name) : Titles.Title(item);
        return (name, null, name, runtime, item.PosterUrl);
    }

    /// <summary>
    /// What follows cur: a shuffle's next item, else what getUpNext names in cur's playlist,
    /// collection or show, from its start; null for nothing, or when the server can't say.
    /// </summary>
    private async Task<Following?> FollowingAsync(PlayRequest cur, CancellationToken cancel)
    {
        try
        {
            if (cur.Queue is { } queue)
            {
                if (queue.Count == 0) return null;
                var shuffled = new PlayRequest(queue[0]) { PositionMs = 0, Queue = [.. queue.Skip(1)] };
                return new Following(shuffled, (await DescribeAsync(shuffled, cancel)).Card, null);
            }
            var up = await SignedIn.Api.Profiles[SignedIn.ProfileId].UpNext[cur.ItemId].GetAsync(q =>
            {
                q.QueryParameters.PlaylistId = cur.PlaylistId;
                q.QueryParameters.Index = cur.PlaylistId is null ? null : cur.Index;
                q.QueryParameters.CollectionId = cur.CollectionId;
            }, cancel);
            if (up?.ItemId is not { } id) return null;
            var next = new PlayRequest(id)
            {
                PositionMs = 0,
                EditionId = up.EditionId,
                PlaylistId = cur.PlaylistId,
                Index = up.Index,
                CollectionId = up.CollectionId ?? cur.CollectionId,
            };
            return new Following(next, up.Title ?? "", await LineAsync(cur, next, cancel), up.Kind == VideoTitleKind.Episode);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>"5 of 27 in MCU Chronological", or "in Name" where the place is unknown; null outside a playlist or collection.</summary>
    private async Task<string?> LineAsync(PlayRequest cur, PlayRequest next, CancellationToken cancel)
    {
        try
        {
            if (cur.PlaylistId is { } playlistId)
            {
                var playlist = await SignedIn.Api.Profiles[SignedIn.ProfileId].Playlists[playlistId].GetAsync(cancellationToken: cancel);
                return next.Index is { } i ? $"{i + 1} of {playlist?.ItemCount ?? 0} in {playlist?.Name}" : $"in {playlist?.Name}";
            }
            if (next.CollectionId is not { } collectionId) return null;
            var collection = await SignedIn.Api.Collections[collectionId].GetAsync(cancellationToken: cancel);
            List<Guid?> movies = [];
            for (int? offset = 0; offset is { } at;)
            {
                var page = await SignedIn.Api.Collections[collectionId].Movies.GetAsync(q =>
                {
                    q.QueryParameters.Limit = 200;
                    q.QueryParameters.Offset = at;
                }, cancel);
                movies.AddRange(page?.Items?.Select(m => m.Id) ?? []);
                offset = page?.NextOffset;
            }
            var n = movies.IndexOf(next.ItemId);
            return n < 0 ? $"in {collection?.Name}" : $"{n + 1} of {movies.Count} in {collection?.Name}";
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    protected override void Streamed(PlaybackStream s)
    {
        OnPropertyChanged(nameof(HasPreviews));
        PickAudio();
    }

    /// <summary>The file's audio tracks, chapters, segments and length: the audio menu, the chapter list and the Skip control.</summary>
    protected override void FileRead(MediaFile? file)
    {
        this.file = file;
        audioTracks = [.. (file?.Tracks ?? []).Where(t => t.Kind == TrackKind.Audio).OrderBy(t => t.StreamIndex ?? 0)];
        fileMs = file?.DurationMs;
        chapters = file is null ? Chapters.None : new Chapters(file.Chapters ?? []);
        ChapterRows.Patch(chapters.Rows, r => r.Key);
        skips = file is null ? null : new SegmentSkips(file.Segments ?? [], Skip(SignedIn.Profile.IntroSkip), Skip(SignedIn.Profile.CreditsSkip));
        PickAudio();
        RefreshAudio();
    }

    /// <summary>In a Watch together auto shows the Skip control instead: a member's skip is a seek, which every member follows.</summary>
    private SkipMode? Skip(SkipMode? mode) => Together is not null && mode == SkipMode.Auto ? SkipMode.Button : mode;

    /// <summary>The track picked, else the server's pick by the profile's audio language, else the file's default.</summary>
    private Track? AudioPlaying()
    {
        if (AudioTrackId is { } id && audioTracks.FirstOrDefault(t => t.Id == id) is { } picked) return picked;
        var language = SignedIn.Profile.AudioLanguage;
        return (MediaText.HasLanguage(language) ? audioTracks.FirstOrDefault(t => MediaText.Language(t.Language) == MediaText.Language(language)) : null)
            ?? MediaText.DefaultAudio(audioTracks);
    }

    /// <summary>A file played whole carries every audio track: the player plays the one in use. An HLS stream carries only it.</summary>
    private void PickAudio()
    {
        if (Stream?.StreamKind != PlaybackStream_streamKind.File || audioTracks.Count < 2 || AudioPlaying() is not { } track) return;
        Player.SelectAudio(audioTracks.ToList().IndexOf(track), audioTracks.Count);
    }

    private void RefreshAudio()
    {
        var playing = AudioPlaying();
        OffersAudio = audioTracks.Count > 1;
        AudioOptions.Patch([.. audioTracks.Where(t => t.Id is not null)
            .Select(t => new TrackOption(t.Id!.Value.ToString(), t.Id, MediaText.TrackLabel(t), null, t == playing))], o => o.Key);
    }

    [RelayCommand]
    private async Task SelectAudioAsync(TrackOption option)
    {
        if (option.TrackId is not { } id || id == AudioPlaying()?.Id || Session is not { } session) return;
        var was = AudioTrackId;
        AudioTrackId = id;
        RefreshAudio();
        PickAudio();
        var selection = new TrackSelection { AudioTrackId = id, SubtitleTrackId = SubtitleTrackId };
        if (!await AdjustAsync(paused => session.TracksAsync(selection, ReportMs, paused)) && AudioTrackId == id)
        {
            // The track before plays again, unless a later pick has replaced this one.
            AudioTrackId = was;
            RefreshAudio();
            PickAudio();
        }
    }

    protected override void Moved(long ms)
    {
        var duration = DurationMs;
        Position = ms / 1000.0;
        Duration = (duration ?? 0) / 1000.0;
        ShowClock();
        if (skips is null || over) return;
        var (show, skip) = skips.Check(ms, duration);
        segment = show;
        SkipLabel = show is null ? null : SegmentSkips.Label(show);
        if (skip is not null) SkipTo(skip);
    }

    /// <summary>The seek bar is held at seconds, which the clock and the chapter show in place of the playhead; null once let go.</summary>
    public void Scrub(double? seconds)
    {
        scrubbing = seconds;
        ShowClock();
    }

    private void ShowClock()
    {
        var at = scrubbing ?? Position;
        var ms = (long)(at * 1000);
        PositionText = TimeText.Clock(at);
        RemainingText = DurationMs is { } d ? "-" + TimeText.Clock((d - ms) / 1000.0) : "";
        ChapterLine = chapters.Line(ms);
        HasPreviousChapter = chapters.Step(ms, forward: false) is not null;
        HasNextChapter = chapters.Step(ms, forward: true) is not null;
    }

    protected override void StateMoved(PlayerState state)
    {
        var was = lastState;
        lastState = state;
        // The viewer's own play or pause goes to every member; one that only follows the shared state is not sent.
        if (state is PlayerState.Playing or PlayerState.Paused && !Adjusting && !over && !IsClosed) Together?.Local();
        Together?.Ready();
        if (Adjusting || over || IsClosed || Session is not { } session) return;
        if (state == PlayerState.Paused && was is PlayerState.Playing or PlayerState.Buffering)
        {
            pausedAt = Time.GetUtcNow();
            Report(session, ReportMs, true);
        }
        else if (state == PlayerState.Playing && pausedAt is { } since)
        {
            pausedAt = null;
            if (Time.GetUtcNow() - since >= LongPause) Run(() => AdjustAsync(paused => session.ResumeAsync(ReportMs, paused)));
            else Report(session, ReportMs, false);
        }
    }

    private void Report(PlaybackSession session, long ms, bool paused) => Run(async () =>
    {
        try
        {
            await session.PositionAsync(ms, paused);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The next throughput report carries the position again.
        }
    });

    public void Play()
    {
        if (CanControl) Player.Play();
    }

    public void Pause()
    {
        if (CanControl) Player.Pause();
    }

    [RelayCommand]
    private void TogglePlay()
    {
        if (IsPlaying || IsBuffering) Pause();
        else Play();
    }

    /// <summary>
    /// The viewer's or a controller's move to seconds, playing on as it was. A segment it lands in
    /// shows its Skip control, and auto leaves it.
    /// </summary>
    public void Seek(double seconds)
    {
        if (!CanControl) return;
        var ms = Clamp((long)(seconds * 1000));
        skips?.Seeked(ms);
        MoveTo(ms);
        Together?.Local();
    }

    [RelayCommand]
    private void SkipBack() => Seek(Position - SkipBackSeconds);

    [RelayCommand]
    private void SkipForward() => Seek(Position + SkipForwardSeconds);

    protected override void Skipped(bool forward)
    {
        if (forward) SkipForward();
        else SkipBack();
    }

    [RelayCommand]
    private void PreviousChapter()
    {
        if (chapters.Step((long)(Position * 1000), forward: false) is { } ms) Seek(ms / 1000.0);
    }

    [RelayCommand]
    private void NextChapter()
    {
        if (chapters.Step((long)(Position * 1000), forward: true) is { } ms) Seek(ms / 1000.0);
    }

    [RelayCommand]
    private void SeekToChapter(ChapterRow row) => Seek(row.Start);

    [RelayCommand]
    private void SkipSegment()
    {
        if (segment is not { } s || !CanControl) return;
        SkipTo(s);
        Together?.Local();
    }

    /// <summary>Credits that end near the file's end end the title, so Up next follows at once.</summary>
    private void SkipTo(MediaSegment s)
    {
        var target = SegmentSkips.Target(s, DurationMs);
        segment = null;
        SkipLabel = null;
        // Short of the end in a Watch together: a seek to the very end ends this player before the others hear of it.
        if (Together is not null && DurationMs is { } end && target >= end) target = Math.Max(0, end - TogetherEndMs);
        if (DurationMs is { } d && target >= d)
        {
            Run(EndedAsync);
            Player.Pause();
            return;
        }
        MoveTo(target);
    }

    private void MoveTo(long ms)
    {
        SeekPlayer(ms);
        if (Session is { } session && !Adjusting) Report(session, ms, Player.State == PlayerState.Paused);
    }

    private long Clamp(long ms) => Math.Max(0, DurationMs is { } d ? Math.Min(ms, d) : ms);

    private bool CanControl => !IsClosed && !over && !Adjusting && Stream is not null && Failure is null;

    /// <summary>Ends the session at the position reached and plays what follows from its start.</summary>
    [RelayCommand]
    private async Task NextAsync()
    {
        if (following is not { } next || !CanControl || Session is not { } session) return;
        var at = ReportMs;
        over = true;
        Player.Pause();
        try
        {
            await session.EndAsync(at);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The server ends a session nobody reports on after 30 minutes.
        }
        await PlayAsync(next.Request);
    }

    /// <summary>
    /// Played to its end: the session ends at its length, as that moves a playlist or collection on,
    /// and the server says what follows; in a Watch together nothing follows.
    /// </summary>
    protected override async Task EndedAsync()
    {
        if (IsClosed || over || Session is not { } session) return;
        over = true;
        segment = null;
        SkipLabel = null;
        try
        {
            await session.EndAsync(DurationMs ?? ReportMs);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The server ends a session nobody reports on after 30 minutes.
        }
        var next = Together is null ? await FollowingAsync(request, Closing) : null;
        if (IsClosed || session != Session) return;
        if (next is null)
        {
            await LeaveAsync();
            SignedIn.Navigator.Back();
            return;
        }
        upNext = next;
        UpNextTitle = $"Up next: {next.Title}";
        UpNextLine = next.Line;
        Autoplay = SignedIn.Profile.Autoplay ?? true;
        ShowsUpNext = true;
        if (Autoplay) StartCountdown();
    }

    private void StartCountdown()
    {
        countdown?.Cancel();
        var cancel = (countdown = CancellationTokenSource.CreateLinkedTokenSource(Closing)).Token;
        Run(async () =>
        {
            for (var n = CountdownSeconds; n > 0; n--)
            {
                UpNextCountdown = $"Plays in {n}s";
                await Task.Delay(TimeSpan.FromSeconds(1), Time, cancel);
            }
            await PlayNowAsync();
        });
    }

    private void StopCountdown()
    {
        countdown?.Cancel();
        countdown = null;
        UpNextCountdown = null;
    }

    [RelayCommand]
    private async Task PlayNowAsync()
    {
        if (upNext is { } next && !IsClosed) await PlayAsync(next.Request);
    }

    [RelayCommand]
    private async Task ToggleAutoplayAsync()
    {
        var on = !Autoplay;
        SetAutoplay(on);
        try
        {
            var profile = await SignedIn.Api.Profiles[SignedIn.ProfileId].Preferences.PutAsync(new ProfilePreferences { Autoplay = on }, cancellationToken: Closing);
            SignedIn.Profile.Autoplay = profile?.Autoplay ?? on;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (Autoplay == on) SetAutoplay(!on);
        }
    }

    private void SetAutoplay(bool on)
    {
        Autoplay = on;
        if (on && ShowsUpNext) StartCountdown();
        else StopCountdown();
    }

    /// <summary>In place of the title that ended, from the start of its own session.</summary>
    private async Task PlayAsync(PlayRequest next)
    {
        StopCountdown();
        upNext = null;
        ShowsUpNext = false;
        UpNextTitle = null;
        UpNextLine = null;
        following = null;
        HasNext = false;
        request = next;
        over = false;
        pausedAt = null;
        segment = null;
        SkipLabel = null;
        runtimeMs = null;
        Failure = null;
        Title = "";
        Subtitle = null;
        Position = 0;
        Duration = 0;
        PositionText = "0:00";
        RemainingText = "";
        ForgetPicks();
        await BeginAsync(Closing);
    }

    public override void Suspend()
    {
        // First, so the pause that follows is not sent to the other members.
        Together?.Suspend();
        base.Suspend();
        if (ShowsUpNext) StopCountdown();
    }

    public override void Resume()
    {
        if (!IsClosed) Together?.Resume();
        if (ShowsUpNext && Autoplay && !IsClosed) StartCountdown();
    }

    /// <summary>Closing takes this device out of its Watch together; the other members watch on.</summary>
    protected override void Shutdown()
    {
        base.Shutdown();
        _ = Together?.QuitAsync(DeleteScopeQueryParameterType.Self);
    }

    bool ISyncPlayer.Paused => Player.State is not (PlayerState.Playing or PlayerState.Buffering);

    long ISyncPlayer.PositionMs => ReportMs;

    bool ISyncPlayer.Transcoding => Stream?.Entry?.Verdict is Verdict.Video_transcode or Verdict.Audio_transcode;

    Loaded ISyncPlayer.Loaded => Stream is null || Adjusting ? Loaded.Starting : Player.State switch
    {
        PlayerState.Opening when ((ISyncPlayer)this).Transcoding => Loaded.Starting,
        PlayerState.Opening or PlayerState.Buffering => Loaded.Buffering,
        _ => Loaded.Ready,
    };

    void ISyncPlayer.Play()
    {
        if (CanControl) Player.Play();
    }

    void ISyncPlayer.Pause()
    {
        if (CanControl) Player.Pause();
    }

    void ISyncPlayer.Seek(long ms)
    {
        if (CanControl) SeekPlayer(Clamp(ms));
    }

    /// <summary>The server discounts the stalls that follow a sync jump.</summary>
    void ISyncPlayer.Jumped(long ms, long driftMs)
    {
        if (Stream?.SessionId is not { } id) return;
        Run(async () =>
        {
            try
            {
                await SignedIn.Api.Playback.Sessions[id].Events.PostAsync(
                    new PlaybackEvent { Kind = PlaybackEventKind.Sync_jump, PositionMs = Math.Max(0, ms), DriftMs = driftMs }, cancellationToken: Closing);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Telemetry; playback carries on.
            }
        });
    }

    /// <summary>Someone ended it for all, or it is gone: the session ends and the player closes, saying who ended it.</summary>
    void ISyncPlayer.Ended(string? notice)
    {
        if (IsClosed) return;
        Notice = notice;
        Run(async () =>
        {
            await LeaveAsync();
            SignedIn.Navigator.Back();
        });
    }
}
