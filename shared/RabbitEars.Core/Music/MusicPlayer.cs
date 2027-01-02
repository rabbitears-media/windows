using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Stations;

namespace RabbitEars.Core.Music;

/// <summary>A song of Up next, as Now playing lists it. Id is the queue entry's, for Jump and Remove; a station's songs are not removable.</summary>
public sealed record QueueRow(int Id, string Number, string Title, string Artist, string Length, string? Artwork, bool Removable = true)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Title, Artist]);
}

/// <summary>The system's transport buttons: the media keys, the Xbox overlay, Windows' media flyout.</summary>
public enum RemoteButton { Play, Pause, Toggle, Next, Previous, Stop }

/// <summary>
/// The music engine, one per sign-in: the mini player, Now playing and the system's transport
/// controls all drive the same one, and it plays on while screens come and go. Each song is its
/// own playback session, started with the device's capability snapshot; the server picks the
/// quality. The queue lives here; the server sees one session per song. A music station tuned in
/// picks every song while the queue waits, and takes only Stop.
/// </summary>
public sealed partial class MusicPlayer : ObservableObject, IDisposable
{
    /// <summary>Queued songs that fail in a row before playback stops.</summary>
    internal const int FailureLimit = 3;

    /// <summary>The report while playing, which keeps Recently played and the server's session current.</summary>
    internal static readonly TimeSpan ReportInterval = TimeSpan.FromSeconds(10);

    private static readonly ConditionalWeakTable<SignedIn, MusicPlayer> Players = [];

    private readonly SignedIn signedIn;
    private readonly IAudioPlayer output;
    private readonly Func<CancellationToken, Task<CapabilitySnapshot>> snapshot;
    private readonly ProfileValues values;
    private AudioQueue queue = new();
    private StationTuner? tuner;
    private PlaybackStream? stream;
    private bool playing;

    /// <summary>Whether the song playing was chosen rather than reached by the queue.</summary>
    private bool picked;

    private int failures;

    /// <summary>Rises with every start and stop, so an answer to an older start is dropped.</summary>
    private int attempt;

    /// <summary>Next songs being opened as one ends; a pause waits for them so the song opens paused.</summary>
    private int opening;

    private TaskCompletionSource? settled;
    private CancellationTokenSource? reporter;

    /// <param name="snapshot">The device's capability snapshot for startPlayback, as the video player sends it.</param>
    public MusicPlayer(SignedIn signedIn, IAudioPlayer output, Func<CancellationToken, Task<CapabilitySnapshot>> snapshot)
    {
        this.signedIn = signedIn;
        this.output = output;
        this.snapshot = snapshot;
        values = new ProfileValues(signedIn);
        output.Volume = Volume = PlaybackViewModel.KeptVolume(values);
        output.PositionChanged += PublishTime;
        output.Ended += OnEnded;
        output.Failed += OnFailed;
        Players.AddOrUpdate(signedIn, this);
    }

    /// <summary>The player of a sign-in, which made it.</summary>
    public static MusicPlayer For(SignedIn signedIn) => Of(signedIn) ?? throw new InvalidOperationException("This sign-in has no music player.");

    internal static MusicPlayer? Of(SignedIn signedIn) => Players.TryGetValue(signedIn, out var player) ? player : null;

    /// <summary>Up next's order when shuffled; random but in tests.</summary>
    internal AudioQueue.Shuffler ShuffleOrder { get; set; } = AudioQueue.RandomOrder;

    internal AudioQueue Queue => queue;

    internal Guid? SessionId => stream?.SessionId;

    /// <summary>A song is current: the mini player and Now playing show.</summary>
    [ObservableProperty]
    public partial bool HasSong { get; private set; }

    /// <summary>A song is current or a station is tuned in, off the air or not: the mini player and Now playing show.</summary>
    [ObservableProperty]
    public partial bool Showing { get; private set; }

    /// <summary>A music station is tuned in: the station picks the songs, and only Stop applies.</summary>
    [ObservableProperty]
    public partial bool Tuned { get; private set; }

    /// <summary>The current song's id, also while it has no stream.</summary>
    [ObservableProperty]
    public partial Guid? CurrentSongId { get; private set; }

    /// <summary>The song whose stream is loaded, which lists mark as playing.</summary>
    [ObservableProperty]
    public partial Guid? PlayingSongId { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string Artist { get; private set; } = "";

    [ObservableProperty]
    public partial string Album { get; private set; } = "";

    /// <summary>"Radiohead · In Rainbows", the desktop mini player's second line.</summary>
    [ObservableProperty]
    public partial string Subtitle { get; private set; } = "";

    /// <summary>The song's art, its album's; the server's URL.</summary>
    [ObservableProperty]
    public partial string? Artwork { get; private set; }

    /// <summary>The album artist, whom the artist name opens.</summary>
    [ObservableProperty]
    public partial Guid? ArtistId { get; private set; }

    [ObservableProperty]
    public partial Guid? AlbumId { get; private set; }

    /// <summary>0 to 1: the volume the video player keeps too.</summary>
    [ObservableProperty]
    public partial double Volume { get; set; }

    partial void OnVolumeChanged(double value)
    {
        var clamped = Math.Clamp(value, 0, 1);
        output.Volume = clamped;
        PlaybackViewModel.Keep(values, clamped);
    }

    /// <summary>Playing, as the listener asked; the Play/Pause button shows Pause.</summary>
    [ObservableProperty]
    public partial bool IsPlaying { get; private set; }

    /// <summary>"Pause" while playing, else "Play".</summary>
    [ObservableProperty]
    public partial string PlayPauseLabel { get; private set; } = "Play";

    /// <summary>Seconds into the song, no further than its length when that is known.</summary>
    [ObservableProperty]
    public partial double Position { get; private set; }

    /// <summary>The song's length in seconds; 0 when unknown.</summary>
    [ObservableProperty]
    public partial double Duration { get; private set; }

    /// <summary>How far through, 0 to 1; 0 with no length.</summary>
    [ObservableProperty]
    public partial double Fraction { get; private set; }

    /// <summary>"1:23".</summary>
    [ObservableProperty]
    public partial string PositionText { get; private set; } = "0:00";

    /// <summary>"4:05", the song's length.</summary>
    [ObservableProperty]
    public partial string DurationText { get; private set; } = "0:00";

    /// <summary>What is left: "-2:42".</summary>
    [ObservableProperty]
    public partial string RemainingText { get; private set; } = "-0:00";

    [ObservableProperty]
    public partial bool Shuffled { get; private set; }

    [ObservableProperty]
    public partial RepeatMode Repeat { get; private set; }

    /// <summary>"Repeat", or "Repeat one".</summary>
    [ObservableProperty]
    public partial string RepeatLabel { get; private set; } = "Repeat";

    /// <summary>"Playing from In Rainbows".</summary>
    [ObservableProperty]
    public partial string PlayingFrom { get; private set; } = "";

    /// <summary>"Playing from In Rainbows · 8 songs · 34m", the desktop's line beside Up next.</summary>
    [ObservableProperty]
    public partial string UpNextLine { get; private set; } = "";

    /// <summary>"Play joins Radio where it is." while a station is tuned in; "" otherwise.</summary>
    [ObservableProperty]
    public partial string JoinLine { get; private set; } = "";

    /// <summary>"Drag a song to reorder. The queue ends after Videotape." while it does not repeat; null with nothing queued.</summary>
    [ObservableProperty]
    public partial string? UpNextHint { get; private set; }

    public ObservableCollection<QueueRow> UpNext { get; } = [];

    /// <summary>The file details panel of the song playing; empty when the stream has none.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AudioDetailGroup> Details { get; private set; } = new List<AudioDetailGroup>();

    /// <summary>One line for an alert with OK; DismissAlert clears it.</summary>
    [ObservableProperty]
    public partial string? Alert { get; private set; }

    /// <summary>Replaces the queue and plays from <paramref name="start"/>. Shuffled, a song picked at random plays first.</summary>
    public Task PlayAsync(IReadOnlyList<MusicSong> songs, int start, string source, Guid? playlistId = null, bool shuffled = false)
    {
        // Songs none of which can play now are passed over, as their rows are.
        if (songs.Count > 0 && songs.All(s => s.Id is { } song && !signedIn.Plays(song))) return Task.CompletedTask;
        var next = new AudioQueue(songs, start, source, playlistId, shuffled, ShuffleOrder) { Repeat = queue.Repeat };
        return BeginAsync(next, picked: true, replacing: true);
    }

    /// <summary>Pauses, as a video starting asks first: a song still opening opens paused, so its session never ends the video's.</summary>
    public async Task PauseAsync()
    {
        // A station cannot pause, so pausing one, as a video starting does, leaves it.
        if (tuner is not null)
        {
            await LeaveStationAsync();
            return;
        }
        if (!playing)
        {
            await Settled();
            return;
        }
        output.Pause();
        playing = false;
        ReportWhilePlaying();
        Publish();
        await Settled();
        await TryReportPositionAsync();
    }

    /// <summary>
    /// Resumes, or after failures stopped playback starts the queue's song again. The server ends a
    /// paused song's session, and its stream, when a video starts on the device or 30 minutes pass
    /// with no report; the song then starts a new session where it stood.
    /// </summary>
    public async Task ResumeAsync()
    {
        if (tuner is { } tuned)
        {
            await RetuneAsync(tuned);
            return;
        }
        if (stream?.SessionId is not { } session)
        {
            if (queue.Current is not null) await BeginAsync(queue, picked: true);
            return;
        }
        var ended = false;
        try
        {
            await ReportPositionAsync();
        }
        catch (ApiFailure failure)
        {
            ended = failure.Status == 404;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
        }
        if (stream?.SessionId != session) return;
        if (ended)
        {
            await BeginAsync(queue, picked: true, positionMs: output.PositionMs);
            return;
        }
        output.Play();
        playing = true;
        ReportWhilePlaying();
        Publish();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task ToggleAsync() => playing ? PauseAsync() : ResumeAsync();

    /// <summary>Moves within the song playing; nothing without a stream.</summary>
    [RelayCommand]
    public void Seek(double seconds)
    {
        if (stream is null) return;
        output.Seek(Math.Max(0, (long)(seconds * 1000)));
        PublishTime();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task NextAsync()
    {
        var next = queue.Clone();
        if (!next.Next(auto: false)) await StopAsync();
        else await BeginAsync(next, picked: true);
    }

    /// <summary>Past the first 3 seconds, or with nothing before, the song restarts.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task PreviousAsync()
    {
        var before = queue.Clone();
        before.Previous();
        if (output.PositionMs > 3000 || before.Index == queue.Index)
        {
            Seek(0);
            return;
        }
        await BeginAsync(before, picked: true);
    }

    /// <summary>Plays an Up next entry now, by its id.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task JumpAsync(int entryId)
    {
        if (tuner is not null) return;
        var jumped = queue.Clone();
        if (jumped.Jump(entryId)) await BeginAsync(jumped, picked: true);
    }

    /// <summary>Ends playback and empties the queue, so the mini player and Now playing go.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task StopAsync()
    {
        queue = new AudioQueue();
        await LeaveStationAsync();
    }

    /// <summary>
    /// Tunes a station in: it picks every song from now on, and the queue is left as it was, for
    /// when the station is stopped. Off the air nothing plays until the tuner wakes the player.
    /// </summary>
    public async Task TuneAsync(Station station)
    {
        tuner?.Dispose();
        var tuned = tuner = new StationTuner(signedIn, station);
        tuned.OnWake = () => stream is null || playing ? RetuneAsync(tuned) : Task.CompletedTask;
        tuned.Changed += Publish;
        Publish();
        await RetuneAsync(tuned);
    }

    /// <summary>Ends the station's session, or whatever plays; the listener's own queue is current again.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task LeaveStationAsync()
    {
        attempt++;
        tuner?.Dispose();
        tuner = null;
        await FinishAsync();
    }

    /// <summary>Ends the session playing and plays what the station has on now at its live position.</summary>
    private async Task RetuneAsync(StationTuner tuned)
    {
        if (tuner != tuned) return;
        var mine = ++attempt;
        await EndSessionAsync();
        try
        {
            var started = await tuned.AskAsync(new StationPlaybackRequest { Live = true, Snapshot = await snapshot(CancellationToken.None) });
            if (mine != attempt || tuner != tuned)
            {
                if (started?.SessionId is { } stale) await EndAsync(stale, 0);
                return;
            }
            if (started is null)
            {
                output.Stop();
                playing = false;
                Publish();
                return;
            }
            Load(started, paused: false);
        }
        catch (Exception e)
        {
            if (mine != attempt) return;
            Alert = ScreenViewModel.Describe(e);
            await LeaveStationAsync();
        }
    }

    public void SetShuffle(bool on)
    {
        queue.SetShuffle(on, ShuffleOrder);
        Publish();
    }

    [RelayCommand]
    public void ToggleShuffle() => SetShuffle(!queue.Shuffled);

    public void SetRepeat(RepeatMode mode)
    {
        queue.Repeat = mode;
        Publish();
    }

    [RelayCommand]
    public void CycleRepeat() => SetRepeat(queue.Repeat.Cycled());

    /// <summary>Moves a song within Up next, by places in Up next, as a list's drag reorders it.</summary>
    public void MoveUpNext(int from, int to)
    {
        queue.MoveUpNext(from, to);
        Publish();
    }

    [RelayCommand]
    public void RemoveFromUpNext(int entryId)
    {
        if (tuner is not null) return;
        queue.Remove(entryId);
        Publish();
    }

    [RelayCommand]
    public void ClearUpNext()
    {
        if (tuner is not null) return;
        queue.ClearUpNext();
        Publish();
    }

    [RelayCommand]
    public void DismissAlert() => Alert = null;

    /// <summary>Shows why a screen's Play played nothing, as the player's own alerts show.</summary>
    internal void Tell(string alert) => Alert = alert;

    /// <summary>A transport button of the system's. Stop pauses, so the queue stays for Play; a station takes only Stop.</summary>
    public Task HandleAsync(RemoteButton button) => tuner is not null ? button == RemoteButton.Stop ? LeaveStationAsync() : Task.CompletedTask : button switch
    {
        RemoteButton.Play => ResumeAsync(),
        RemoteButton.Pause or RemoteButton.Stop => PauseAsync(),
        RemoteButton.Toggle => ToggleAsync(),
        RemoteButton.Next => NextAsync(),
        _ => PreviousAsync(),
    };

    /// <summary>Calls changed whenever the current or playing song changes, until disposed.</summary>
    public IDisposable OnSongChanged(Action changed)
    {
        void Handler(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(CurrentSongId) or nameof(PlayingSongId)) changed();
        }
        PropertyChanged += Handler;
        return new Unsubscribe(() => PropertyChanged -= Handler);
    }

    /// <summary>The ten-second report while playing.</summary>
    internal async Task TickAsync()
    {
        if (playing) await TryReportPositionAsync();
    }

    internal async Task SongEndedAsync()
    {
        if (tuner is { } tuned)
        {
            await RetuneAsync(tuned);
            return;
        }
        failures = 0;
        await EndSessionAsync();
        var next = queue.Clone();
        if (!next.Next(auto: true))
        {
            await StopAsync();
            return;
        }
        // Paused meanwhile, as a video opening does: the next song waits for Resume to open it.
        if (!playing)
        {
            queue = next;
            Publish();
            return;
        }
        opening++;
        try
        {
            await BeginAsync(next, picked: false);
        }
        finally
        {
            if (--opening == 0)
            {
                settled?.TrySetResult();
                settled = null;
            }
        }
    }

    /// <summary>The player refused the stream: the server marks the entry bad and answers with the next; with none left the song cannot play.</summary>
    internal async Task OutputFailedAsync(string reason)
    {
        if (stream?.SessionId is not { } session || CurrentSong is not { } song) return;
        var report = new PlaybackEvent { Kind = PlaybackEventKind.Client_failure, PositionMs = output.PositionMs, Reason = reason.Length > 500 ? reason[..500] : reason };
        try
        {
            var update = await signedIn.Api.Playback.Sessions[session].Events.PostAsync(report);
            if (stream?.SessionId != session) return;
            if (update?.Stream is not { } next) return;
            if (update.Action == PlaybackUpdate_action.Restart) Load(next, paused: !playing);
            else stream = next;
        }
        catch (Exception e) when (e is ApiFailure or HttpRequestException or TaskCanceledException)
        {
            if (stream?.SessionId != session) return;
            if (tuner is not null)
            {
                Alert = $"“{song.Title}” can’t be played";
                await LeaveStationAsync();
                return;
            }
            await FinishAsync();
            // With the server out of reach the song stays current, for Play to start it again.
            if (e is ApiFailure) await CannotPlayAsync(song, queue, picked);
        }
    }

    /// <summary>
    /// Starts the queue's current song in a new session while the song playing carries on, so a
    /// chosen one that cannot play leaves it. Unless replacing, the queue only moves to it, keeping
    /// edits made meanwhile.
    /// </summary>
    private async Task BeginAsync(AudioQueue candidate, bool picked, bool replacing = false, long positionMs = 0)
    {
        if (candidate.Current is not { } entry) return;
        var mine = ++attempt;
        var wasPlaying = playing;
        if (picked) failures = 0;
        PlaybackStream? started;
        try
        {
            var request = new PlaybackRequest
            {
                ProfileId = signedIn.ProfileId,
                ItemId = entry.Song.Id,
                PositionMs = positionMs,
                PlaylistId = candidate.PlaylistId,
                Snapshot = await snapshot(CancellationToken.None),
            };
            started = await signedIn.Api.Playback.Sessions.PostAsync(request);
        }
        catch (Exception e) when (e is ApiFailure or HttpRequestException or TaskCanceledException)
        {
            started = null;
        }
        if (mine != attempt)
        {
            if (started?.SessionId is { } stale) await EndAsync(stale, 0);
            return;
        }
        if (started?.SessionId is null)
        {
            await CannotPlayAsync(entry.Song, candidate, picked);
            return;
        }
        await EndSessionAsync();
        // A stop or a newer start while the old session ended wins.
        if (mine != attempt)
        {
            await EndAsync(started.SessionId.Value, 0);
            return;
        }
        tuner?.Dispose();
        tuner = null;
        if (replacing || !queue.Settle(entry.Id, candidate, ShuffleOrder)) queue = candidate;
        this.picked = picked;
        Load(started, paused: wasPlaying && !playing);
    }

    /// <summary>A chosen song alerts once. A queued one is skipped silently until FailureLimit in a row stop playback with one alert.</summary>
    private async Task CannotPlayAsync(MusicSong song, AudioQueue candidate, bool picked)
    {
        if (picked)
        {
            Alert = $"“{song.Title}” can’t be played";
            Publish();
            return;
        }
        failures++;
        var next = candidate.Clone();
        if (failures >= FailureLimit || !next.Next(auto: false))
        {
            if (failures >= FailureLimit) Alert = "These songs can’t be played";
            failures = 0;
            await FinishAsync();
            return;
        }
        await BeginAsync(next, picked: false);
    }

    private void Load(PlaybackStream started, bool paused)
    {
        stream = started;
        output.Load(signedIn.Server.MediaUri(started.StreamUrl ?? ""), started.PositionMs ?? 0);
        if (paused) output.Pause();
        else output.Play();
        playing = !paused;
        Publish();
        ReportWhilePlaying();
    }

    /// <summary>Ticks every report interval while playing; a pause stops it.</summary>
    private void ReportWhilePlaying()
    {
        reporter?.Cancel();
        reporter = null;
        if (!playing) return;
        var cancel = (reporter = new CancellationTokenSource()).Token;
        _ = RunReporterAsync(cancel);
    }

    private async Task RunReporterAsync(CancellationToken cancel)
    {
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                await Task.Delay(ReportInterval, signedIn.Time, cancel);
                await TickAsync();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task FinishAsync()
    {
        await EndSessionAsync();
        output.Stop();
        playing = false;
        Publish();
    }

    private async Task EndSessionAsync()
    {
        reporter?.Cancel();
        reporter = null;
        if (stream?.SessionId is not { } session) return;
        var position = output.PositionMs;
        stream = null;
        await EndAsync(session, position);
    }

    private async Task EndAsync(Guid session, long positionMs)
    {
        try
        {
            await signedIn.Api.Playback.Sessions[session].DeleteAsync(q => q.QueryParameters.PositionMs = positionMs);
        }
        catch (Exception e) when (e is ApiFailure or HttpRequestException or TaskCanceledException)
        {
            // The server ends a session with no report for 30 minutes.
        }
    }

    private Task ReportPositionAsync() => stream?.SessionId is { } session
        ? signedIn.Api.Playback.Sessions[session].Position.PutAsync(new PositionReport { PositionMs = output.PositionMs, Paused = !playing })
        : Task.CompletedTask;

    private async Task TryReportPositionAsync()
    {
        try
        {
            await ReportPositionAsync();
        }
        catch (Exception e) when (e is ApiFailure or HttpRequestException or TaskCanceledException)
        {
        }
    }

    private Task Settled() => opening == 0
        ? Task.CompletedTask
        : (settled ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    private void OnEnded() => _ = SongEndedAsync();

    private void OnFailed(string reason) => _ = OutputFailedAsync(reason);

    /// <summary>The song playing: the station's on now while one is tuned in, else the queue's.</summary>
    private MusicSong? CurrentSong => tuner is { } tuned ? tuned.Station.OnAir?.Now?.Song : queue.Current?.Song;

    private void Publish()
    {
        var song = CurrentSong;
        var station = tuner?.Station;
        var waiting = station is null ? "" : station.OnAir is { } onAir ? StationText.Waiting(onAir, signedIn.Time.LocalTimeZone, signedIn.Time.GetUtcNow()) : "Off the air";
        // Ahead of the song's ids, so what OnSongChanged calls reads the new song's artist and album.
        ArtistId = song?.AlbumArtistId;
        AlbumId = song?.AlbumId;
        HasSong = song is not null;
        Showing = song is not null || station is not null;
        Tuned = station is not null;
        CurrentSongId = song?.Id;
        PlayingSongId = stream is null ? null : song?.Id;
        Title = song?.Title ?? station?.Name ?? "";
        Artist = song?.ArtistName ?? "";
        Album = song?.AlbumTitle ?? "";
        Subtitle = song is null && station is not null ? waiting : Words.Join(song?.ArtistName, station?.Name ?? song?.AlbumTitle);
        Artwork = song?.PosterUrl ?? station?.ImageUrl;
        IsPlaying = playing;
        PlayPauseLabel = playing ? "Pause" : "Play";
        Shuffled = queue.Shuffled;
        Repeat = queue.Repeat;
        RepeatLabel = queue.Repeat.Label();
        if (station is not null)
        {
            var coming = station.OnAir?.UpNext?.Select(p => p.Song).OfType<MusicSong>().ToList() ?? [];
            UpNext.Patch([.. coming.Select((m, i) => Row(i, i, m, removable: false))], r => r.Id);
            PlayingFrom = song is null ? waiting : $"On {station.Name}";
            UpNextLine = $"On {station.Name}";
            JoinLine = $"Play joins {station.Name} where it is.";
            UpNextHint = "The station sets the order. Songs cannot be skipped, reordered or removed.";
        }
        else
        {
            var upNext = queue.UpNext;
            UpNext.Patch([.. upNext.Select((e, i) => Row(e.Id, i, e.Song, removable: true))], r => r.Id);
            JoinLine = "";
            PlayingFrom = song is null ? "" : $"Playing from {queue.Source}";
            UpNextLine = song is null ? "" : $"{PlayingFrom} · {MusicText.Songs(upNext.Count, upNext.Sum(e => e.Song.DurationMs ?? 0))}";
            UpNextHint = upNext.Count > 0 && queue.Repeat == RepeatMode.Off ? $"Drag a song to reorder. The queue ends after {upNext[^1].Song.Title}." : null;
        }
        Details = stream?.Audio is { } audio ? MusicText.AudioDetails(audio) : new List<AudioDetailGroup>();
        PublishTime();
    }

    private static QueueRow Row(int id, int index, MusicSong song, bool removable) =>
        new(id, (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), song.Title ?? "", song.ArtistName ?? "", MusicText.Length(song.DurationMs), song.PosterUrl, removable);

    private void PublishTime()
    {
        var duration = (CurrentSong?.DurationMs ?? 0) / 1000.0;
        var position = stream is null ? 0 : output.PositionMs / 1000.0;
        if (duration > 0) position = Math.Min(position, duration);
        Position = position;
        Duration = duration;
        Fraction = duration > 0 ? Math.Max(0, position / duration) : 0;
        PositionText = TimeText.Clock(position);
        DurationText = TimeText.Clock(duration);
        RemainingText = "-" + TimeText.Clock(Math.Max(0, duration - position));
    }

    public void Dispose()
    {
        attempt++;
        reporter?.Cancel();
        output.PositionChanged -= PublishTime;
        output.Ended -= OnEnded;
        output.Failed -= OnFailed;
        tuner?.Dispose();
        if (stream?.SessionId is { } session) _ = EndAsync(session, output.PositionMs);
        stream = null;
        output.Stop();
        Players.Remove(signedIn);
    }

    private sealed class Unsubscribe(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}
