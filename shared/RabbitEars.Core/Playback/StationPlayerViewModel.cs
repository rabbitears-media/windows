using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Playback;

/// <summary>
/// A station tuned in, full screen: its one continuous stream from the live edge, or the program on
/// now, with no pause or seek. It asks again as a program ends, shows the station's identity while
/// it is off the air and asks again when it resumes, and retries a server that failed, later each time.
/// </summary>
public sealed partial class StationPlayerViewModel : PlaybackViewModel
{
    /// <summary>Asks come a second apart at the soonest, so a stream that ends at once cannot retune in a tight loop.</summary>
    internal static readonly TimeSpan RetuneGap = TimeSpan.FromSeconds(1);

    /// <summary>A failed ask is asked again after 5 s, twice as long each time after, this many times.</summary>
    internal const int Retries = 6;

    // A device whose clock runs ahead of the server's has passed a program's end before the server has.
    private static readonly TimeSpan MinimumWait = TimeSpan.FromSeconds(1);

    private readonly Guid stationId;
    private Station? station;
    private StationOnAir? onAir;
    private bool live;
    private DateTimeOffset? wakeAt;
    private CancellationTokenSource? waker;
    private DateTimeOffset? answered;
    private int failures;
    private bool tuning;
    private bool tuneAgain;

    public StationPlayerViewModel(SignedIn signedIn, StationPlayerRoute route) : base(signedIn)
    {
        stationId = route.StationId;
    }

    /// <summary>Nothing is on: the station's identity shows (Artwork, Title, WaitingLine) in place of the picture.</summary>
    [ObservableProperty]
    public partial bool OffAir { get; private set; }

    /// <summary>"Up next at 4:00 PM: Salt and Ember", "Back Tuesday at 8:00 PM", "Off the air".</summary>
    [ObservableProperty]
    public partial string? WaitingLine { get; private set; }

    /// <summary>The station's image, the server's own URL; null for none.</summary>
    [ObservableProperty]
    public partial string? Artwork { get; private set; }

    /// <summary>How far through the program on the station is by its schedule, 0 to 1, which every viewer shares.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    /// <summary>"12:34" into the program by the schedule.</summary>
    [ObservableProperty]
    public partial string ElapsedText { get; private set; } = "0:00";

    /// <summary>"-12:34" left of the program by the schedule.</summary>
    [ObservableProperty]
    public partial string RemainingText { get; private set; } = "-0:00";

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var read = await SignedIn.Api.Stations[stationId].GetAsync(cancellationToken: cancel);
        if (read is not null) Show(read);
        await TuneAsync();
    }

    /// <summary>
    /// Ends the session playing and asks for what is on, at its live position. While an ask is in
    /// flight this asks once more after it, as that one may have been answered before the change.
    /// </summary>
    private async Task TuneAsync()
    {
        if (IsClosed) return;
        if (tuning)
        {
            tuneAgain = true;
            return;
        }
        tuning = true;
        try
        {
            do
            {
                tuneAgain = false;
                if (Session is { } ending)
                {
                    try
                    {
                        await ending.EndAsync(null);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        // The server ends a session nobody reports on after 30 minutes.
                    }
                }
                await AskAsync();
            }
            while (tuneAgain && !IsClosed);
        }
        finally
        {
            tuning = false;
        }
    }

    private async Task AskAsync()
    {
        if (answered is { } last && last + RetuneGap - Time.GetUtcNow() is { Ticks: > 0 } gap) await Task.Delay(gap, Time, Closing);
        if (IsClosed) return;
        StationOnAir? tuned = null;
        var session = Session = new PlaybackSession(SignedIn.Api, async (_, c) =>
        {
            var answer = await SignedIn.Api.Stations[stationId].Playback.PostAsync(new StationPlaybackRequest
            {
                Live = true,
                AudioTrackId = AudioTrackId,
                SubtitleTrackId = SubtitleTrackId,
                Snapshot = await SnapshotAsync(Quality),
            }, cancellationToken: c) ?? throw new InvalidOperationException("The server answered no stream.");
            tuned = answer.OnAir;
            return answer.Stream ?? throw new InvalidOperationException("The server answered no stream.");
        });
        try
        {
            var stream = await session.StartAsync(null, Closing);
            failures = 0;
            if (IsClosed || session != Session) return;
            Failure = null;
            OffAir = false;
            WaitingLine = null;
            live = stream.Live == true;
            if (tuned is not null) Show(tuned);
            Wake(tuned?.Now?.EndsAt ?? (live ? tuned?.Next?.StartsAt : null));
            Load(stream);
        }
        catch (ApiFailure f) when (f.Code == "off_air")
        {
            failures = 0;
            Failure = null;
            live = false;
            Player.Close();
            OffAir = true;
            // The refusal carries only when; the station says whether that is a gap or off schedule, and what is next.
            if (await ReadAsync() is { } fresh) Show(fresh);
            WaitingLine = onAir is { } now ? StationText.Waiting(now, Time) : "Off the air";
            Wake(f.ResumesAt);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (e is not ApiFailure { Status: < 500 })
            {
                failures++;
                Wake(failures > Retries ? null : Time.GetUtcNow() + TimeSpan.FromSeconds(5 * Math.Pow(2, failures - 1)));
            }
            Failure = e is ApiFailure { Status: 409 } ? CannotPlay : Describe(e);
        }
        finally
        {
            answered = Time.GetUtcNow();
        }
    }

    /// <summary>The station as the server reads it now; null when it can't.</summary>
    private async Task<Station?> ReadAsync()
    {
        try
        {
            return await SignedIn.Api.Stations[stationId].GetAsync(cancellationToken: Closing);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    private void Show(Station read)
    {
        station = read;
        Title = read.Name ?? "";
        Artwork = read.ImageUrl;
        if (read.OnAir is { } now) Show(now);
    }

    private void Show(StationOnAir now)
    {
        onAir = now;
        Subtitle = StationText.Lines(now, station?.Kind, Time).FirstOrDefault();
        Moved(0);
    }

    /// <summary>
    /// Asks again at at, or on a live stream reads what is on; nothing for null, when nothing more
    /// is scheduled or the last retry failed.
    /// </summary>
    private void Wake(DateTimeOffset? at)
    {
        waker?.Cancel();
        wakeAt = at;
        if (at is not { } when || IsClosed) return;
        var cancel = (waker = CancellationTokenSource.CreateLinkedTokenSource(Closing)).Token;
        Run(async () =>
        {
            var wait = when - Time.GetUtcNow();
            await Task.Delay(wait < MinimumWait ? MinimumWait : wait, Time, cancel);
            // Asking again replaces this waker: the ask runs on Closing alone.
            if (live) await FollowAsync();
            else await TuneAsync();
        });
    }

    /// <summary>A live stream plays on through programs: what is on is read again at each change, or in a minute when the read fails.</summary>
    private async Task FollowAsync()
    {
        var fresh = await ReadAsync();
        if (fresh is not null) Show(fresh);
        Wake(fresh is null ? Time.GetUtcNow() + TimeSpan.FromMinutes(1) : fresh.OnAir?.Now?.EndsAt ?? fresh.OnAir?.Next?.StartsAt);
    }

    /// <summary>
    /// The stream ended. Ahead of the program's scheduled end, as for a file shorter than its
    /// runtime, the wake at that end asks: asking now would join the same program past its end. A
    /// live stream ends with its last program, which the player reaches a little ahead of the
    /// schedule, so the ask waits for that end.
    /// </summary>
    protected override async Task EndedAsync()
    {
        if (live)
        {
            if (onAir?.Now?.EndsAt is { } end && end - Time.GetUtcNow() is { Ticks: > 0 } left) await Task.Delay(left, Time, Closing);
        }
        else if (wakeAt is { } at && at - Time.GetUtcNow() > TimeSpan.FromSeconds(2)) return;
        await TuneAsync();
    }

    /// <summary>No entry of the plan plays here: the station is asked again, which answers the program or says why not.</summary>
    protected override Task NothingLeftAsync() => TuneAsync();

    /// <summary>The program's place by the schedule, which runs on whatever the player does.</summary>
    protected override void Moved(long ms)
    {
        if (onAir?.Now is not { StartsAt: { } start, EndsAt: { } end })
        {
            Progress = 0;
            ElapsedText = "0:00";
            RemainingText = "-0:00";
            return;
        }
        var total = Math.Max(1, (end - start).TotalSeconds);
        var elapsed = Math.Clamp((Time.GetUtcNow() - start).TotalSeconds, 0, total);
        Progress = elapsed / total;
        ElapsedText = TimeText.Clock(elapsed);
        RemainingText = "-" + TimeText.Clock(total - elapsed);
    }

    /// <summary>
    /// Back in the foreground: the station has moved on while the player was paused, so it tunes in
    /// at the live position again; off the air it waits on, and after the last retry it asks at once.
    /// </summary>
    public override void Resume()
    {
        if (IsClosed) return;
        if (failures > Retries)
        {
            failures = 0;
            Wake(Time.GetUtcNow());
        }
        else if (!OffAir && Stream is not null) Run(TuneAsync);
        else Wake(wakeAt);
    }

    protected override void Shutdown()
    {
        waker?.Cancel();
        base.Shutdown();
    }
}

/// <summary>The words of a station's player. Times are this device's; the server's clock decided them.</summary>
internal static class StationText
{
    /// <summary>A song by its artist, an episode by its show and code, a movie with its edition, a video by its title.</summary>
    public static string Title(StationProgram program)
    {
        if (program.Song is { } song) return Words.Join(song.Title, song.ArtistName);
        if (program.Video is { } video) return video.Title ?? "";
        if (program.Item is not { } item) return "";
        if (program.Show is { } show) return Words.Join(Titles.Title(show), Titles.EpisodeCode(item));
        return Words.Join(Titles.Title(item), program.EditionName);
    }

    /// <summary>What is on and next, or what is next and when, or when the station is back.</summary>
    public static IReadOnlyList<string> Lines(StationOnAir onAir, PlaylistKind? kind, TimeProvider time)
    {
        if (onAir.Status != StationStatus.On_air) return [Waiting(onAir, time)];
        List<string> lines = [];
        if (onAir.Now is { } now) lines.Add($"On now: {Title(now)}");
        if (onAir.Next is { } next)
            lines.Add(kind == PlaylistKind.Music || next.StartsAt is not { } at ? $"Next: {Title(next)}" : $"Next: {Title(next)} at {Clock(at, time)}");
        return lines;
    }

    /// <summary>The identity screen's line: what is next and when between programs, when the station is back off schedule.</summary>
    public static string Waiting(StationOnAir onAir, TimeProvider time)
    {
        if (onAir.Next is not { StartsAt: { } at } next) return "Off the air";
        if (onAir.Status != StationStatus.Off_schedule) return $"Up next at {Clock(at, time)}: {Title(next)}";
        var local = TimeZoneInfo.ConvertTime(at, time.LocalTimeZone);
        var today = TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).Date;
        var day = local.Date == today ? "today" : local.DayOfWeek.ToString();
        return $"Back {day} at {Clock(at, time)}";
    }

    private static string Clock(DateTimeOffset at, TimeProvider time) =>
        TimeZoneInfo.ConvertTime(at, time.LocalTimeZone).ToString("h:mm tt", CultureInfo.InvariantCulture);
}
