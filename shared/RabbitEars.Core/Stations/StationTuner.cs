using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Stations;

/// <summary>
/// Tuned in to one station: asks for playback, keeps what the server says is on, and wakes the
/// player to ask again at the program's end or, off the air, when the station resumes. A live
/// stream plays on through programs, so a program's end only reads what is on.
/// </summary>
public sealed class StationTuner(SignedIn signedIn, Station station) : IDisposable
{
    /// <summary>Asks come a second apart at the soonest, so a stream that ends at once cannot retune in a tight loop.</summary>
    internal static readonly TimeSpan RetuneGap = TimeSpan.FromSeconds(1);

    // A device whose clock runs ahead of the server's has passed a program's end before the server has.
    private static readonly TimeSpan MinimumWait = TimeSpan.FromSeconds(1);

    private CancellationTokenSource? waker;
    private DateTimeOffset? answered;

    /// <summary>The station with what is on, from the last answer.</summary>
    public Station Station { get; private set; } = station;

    /// <summary>The last ask answered off_air: the station's identity shows instead of a program.</summary>
    public bool OffAir { get; private set; }

    /// <summary>The last ask answered the station's one continuous stream.</summary>
    public bool Live { get; private set; }

    /// <summary>When the player asks again, or a live stream's station is read; null when nothing more is scheduled.</summary>
    public DateTimeOffset? WakeAt { get; private set; }

    /// <summary>Called when <see cref="WakeAt"/> passes, except on a live stream, which only reads the station.</summary>
    public Func<Task>? OnWake { get; set; }

    /// <summary>Raised when what is on changed without an ask: a live stream's read.</summary>
    public event Action? Changed;

    /// <summary>
    /// Tunes in: the stream of what is on at its live position, or null when the station is off the
    /// air. Any other refusal is thrown.
    /// </summary>
    public async Task<PlaybackStream?> AskAsync(StationPlaybackRequest request)
    {
        var time = signedIn.Time;
        if (answered is { } last && last + RetuneGap - time.GetUtcNow() is { Ticks: > 0 } gap) await Task.Delay(gap, time);
        try
        {
            var tuned = await signedIn.Api.Stations[Station.Id!.Value].Playback.PostAsync(request)
                ?? throw new InvalidOperationException("The server answered no stream.");
            var stream = tuned.Stream ?? throw new InvalidOperationException("The server answered no stream.");
            Station.OnAir = tuned.OnAir;
            OffAir = false;
            Live = stream.Live == true;
            Wake(tuned.OnAir?.Now?.EndsAt ?? (Live ? tuned.OnAir?.Next?.StartsAt : null));
            return stream;
        }
        catch (ApiFailure f) when (f.Code == "off_air")
        {
            OffAir = true;
            Live = false;
            // The refusal carries only when; the station says whether that is a gap or off schedule, and what is next.
            if (await ReadAsync() is { } fresh) Station = fresh;
            Wake(f.ResumesAt);
            return null;
        }
        finally
        {
            answered = time.GetUtcNow();
        }
    }

    /// <summary>Stops waking, as on leaving the station.</summary>
    public void Cancel()
    {
        waker?.Cancel();
        waker = null;
        WakeAt = null;
    }

    public void Dispose() => Cancel();

    /// <summary>The station as the replica reads it now; null when it can't.</summary>
    private async Task<Station?> ReadAsync()
    {
        try
        {
            return await StationReads.StationAsync(signedIn, Station.Id!.Value);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    private void Wake(DateTimeOffset? at)
    {
        waker?.Cancel();
        WakeAt = at;
        if (at is not { } when) return;
        var cancel = (waker = new CancellationTokenSource()).Token;
        _ = WaitAsync(when, cancel);
    }

    private async Task WaitAsync(DateTimeOffset when, CancellationToken cancel)
    {
        try
        {
            var wait = when - signedIn.Time.GetUtcNow();
            await Task.Delay(wait < MinimumWait ? MinimumWait : wait, signedIn.Time, cancel);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        // Asking again replaces this waker, so the ask runs on its own, not on this waker's token.
        if (Live) await FollowAsync();
        else if (OnWake is { } wake) await wake();
    }

    /// <summary>Reads what is on now and waits for its end or the next start; a station that cannot be read is read again in a minute.</summary>
    private async Task FollowAsync()
    {
        var fresh = await ReadAsync();
        if (fresh is not null)
        {
            Station = fresh;
            Changed?.Invoke();
        }
        Wake(fresh is null ? signedIn.Time.GetUtcNow() + TimeSpan.FromMinutes(1) : fresh.OnAir?.Now?.EndsAt ?? fresh.OnAir?.Next?.StartsAt);
    }
}
