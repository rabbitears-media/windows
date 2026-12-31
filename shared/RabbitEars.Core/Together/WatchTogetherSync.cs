using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Api.WatchTogether.Item;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Together;

/// <summary>What the player holds at its position: starting while the server prepares the stream, ready once it can play at once.</summary>
internal enum Loaded
{
    Starting,
    Buffering,
    Ready,
}

/// <summary>The player as Watch together drives it, positions in ms. These calls are the controller's own, never the viewer's.</summary>
internal interface ISyncPlayer
{
    bool Paused { get; }

    long PositionMs { get; }

    bool Transcoding { get; }

    Loaded Loaded { get; }

    void Play();

    void Pause();

    void Seek(long ms);

    /// <summary>The player was seeked to the shared position at ms, driftMs from it before, positive ahead.</summary>
    void Jumped(long ms, long driftMs);

    /// <summary>The Watch together ended without this device leaving it: the player closes, saying notice if there is one.</summary>
    void Ended(string? notice);
}

/// <summary>A row of the waiting list: Busy spins its mark, Ready ticks it, Dimmed is a device not responding.</summary>
public sealed record WaitingRow(string Key, string Name, string Details, bool Ready, bool Busy, bool Dimmed);

/// <summary>
/// Keeps one player in step with the Watch together it plays in. The server holds the shared state
/// and answers each change at once to a held poll; its answer always wins. Every play, pause and
/// seek takes effect at one instant on the server's clock, which this estimates from quick answers,
/// and the player follows it there; a playing player more than the drift allowance from the shared
/// position seeks to it. This device waits for everyone: a play holds every player paused on one
/// frame until each reports itself ready. The viewer's own play, pause and seek reach it through
/// <see cref="Local"/>; what it does to the player itself is never sent back.
/// </summary>
public sealed partial class WatchTogetherSync : ObservableObject, IDisposable
{
    /// <summary>A playing player this far from the shared position seeks to it.</summary>
    internal const long DriftMs = 500;

    /// <summary>The same on a transcode, where each seek can cost the encoder a restart and the player a stall.</summary>
    internal const long TranscodeDriftMs = 3000;

    /// <summary>A viewer's own seek is one at least this far; nearer is the player catching up.</summary>
    internal const long SeekMs = 2000;

    /// <summary>After a correcting seek, the player is left this long to buffer before the next.</summary>
    internal const long SettleMs = 3000;

    /// <summary>The most a correction aims ahead for its seek's lag; under SeekMs, so its own seek never reads as the viewer's.</summary>
    internal const long MaxLagMs = 1500;

    /// <summary>Quick answers sampled for the clock before polls are held.</summary>
    internal const int Samples = 3;

    internal static readonly TimeSpan RetryFirst = TimeSpan.FromSeconds(1);

    /// <summary>The longest a failed poll waits: under the server's 30 s for a member to count as present.</summary>
    internal static readonly TimeSpan RetryAtMost = TimeSpan.FromSeconds(15);

    internal static readonly TimeSpan LeftFor = TimeSpan.FromSeconds(4);

    /// <summary>A hold shorter than this shows no waiting list.</summary>
    internal static readonly TimeSpan WaitingAfter = TimeSpan.FromSeconds(1);

    /// <summary>Once all are ready, every row shows ticked this long as playback starts.</summary>
    internal static readonly TimeSpan TickedFor = TimeSpan.FromMilliseconds(500);

    private readonly SignedIn signedIn;
    private readonly ISyncPlayer player;
    private readonly CancellationTokenSource stopping = new();
    private CancellationTokenSource? running;
    private CancellationTokenSource? due;
    private CancellationTokenSource? ticking;
    private CancellationTokenSource? leftNotice;
    private CancellationTokenSource? waitingTimer;
    private WatchTogether? wt;
    private long offset;
    private long bestTrip = long.MaxValue;
    private int? trip;
    private int sampled;
    private bool busy;
    private bool catching;
    private long settled;
    private long lag;
    private bool aimed;
    private (Guid Hold, WatchTogetherReadinessInput_status Status)? told;
    private TimeSpan retryAfter;
    private Guid? shownHold;
    private bool waitingDone;
    private string? left;

    internal WatchTogetherSync(SignedIn signedIn, Guid watchTogetherId, ISyncPlayer player)
    {
        this.signedIn = signedIn;
        Id = watchTogetherId;
        this.player = player;
    }

    public Guid Id { get; }

    /// <summary>This device is in it: play, pause and seek go to every member.</summary>
    public bool InSync => !Stopped;

    /// <summary>"In sync with Helga and Jason", or "Watch Together" alone in it; null once left.</summary>
    [ObservableProperty]
    public partial string? SyncLabel { get; private set; }

    /// <summary>"Helga left" for a few seconds, else "Helga paused" while another member's pause holds; null for none.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>What Back asks first while others watch on ("Helga and Jason are still watching Dune."); null closes at once.</summary>
    [ObservableProperty]
    public partial string? StillWatching { get; private set; }

    /// <summary>The waiting card shows over the paused player: a hold has lasted a second, or all just turned ready.</summary>
    [ObservableProperty]
    public partial bool ShowsWaiting { get; private set; }

    /// <summary>A row per device the hold waits for, the earliest to join first.</summary>
    public ObservableCollection<WaitingRow> Waiting { get; } = [];

    internal WatchTogether? State => wt;

    internal long OffsetMs => offset;

    private bool Stopped => stopping.IsCancellationRequested;

    private TimeProvider Time => signedIn.Time;

    private long Now => Time.GetUtcNow().ToUnixTimeMilliseconds();

    private long ServerNow => Now + offset;

    private long Allowance => player.Transcoding && wt?.Hold is null ? TranscodeDriftMs : DriftMs;

    /// <summary>The shared position at a server instant: as of the latest change, run on while playing.</summary>
    internal long Expected(long? at = null) => wt is null ? 0
        : (wt.EffectivePositionMs ?? 0) + (wt.Playing == true ? Math.Max(0, (at ?? ServerNow) - (wt.EffectiveAtMs ?? 0)) : 0);

    /// <summary>Samples the clock, then polls for each change, until stopped, suspended or refused.</summary>
    public void Start()
    {
        if (Stopped || running is not null) return;
        var cancel = (running = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token)).Token;
        Run(() => PollAsync(cancel));
    }

    /// <summary>The app went to the background: nothing polls or corrects until Resume; the server drops a member unheard for 30 s.</summary>
    public void Suspend()
    {
        running?.Cancel();
        running = null;
        CancelDue();
        StopTicking();
    }

    public void Resume()
    {
        sampled = 0;
        bestTrip = long.MaxValue;
        Start();
    }

    private async Task PollAsync(CancellationToken cancel)
    {
        var retry = RetryFirst;
        while (!cancel.IsCancellationRequested)
        {
            var quick = sampled < Samples;
            var version = wt?.Version;
            var began = Now;
            var answered = await RequestAsync(quick ? null : version, cancel);
            if (cancel.IsCancellationRequested) return;
            if (answered is null)
            {
                // Refused: signed out or locked, the server answers no poll.
                return;
            }
            if (answered == false)
            {
                await Task.Delay(retryAfter > retry ? Min(retryAfter, RetryAtMost) : retry, Time, cancel);
                retry = Min(retry * 2, RetryAtMost);
                continue;
            }
            retry = RetryFirst;
            if (quick && ++sampled == Samples) Tick();
            // A hold that ran out is asked again at once: a change in the gap would be heard late. An answer that came back unchanged and quick waits.
            else if (!quick && wt?.Version == version && Now - began < 1000) await Task.Delay(TimeSpan.FromSeconds(1), Time, cancel);
        }
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    /// <summary>One poll, held for the next version when given; true answered, false failed, null refused.</summary>
    private async Task<bool?> RequestAsync(int? after, CancellationToken cancel)
    {
        var sent = Now;
        WatchTogether? next;
        try
        {
            next = await signedIn.Api.WatchTogether[Id].GetAsync(q =>
            {
                q.QueryParameters.AfterVersion = after;
                q.QueryParameters.RttMs = trip;
                q.QueryParameters.Waits = true;
            }, cancel);
        }
        catch (ApiFailure f)
        {
            retryAfter = f.RetryAfter ?? TimeSpan.Zero;
            // Gone: it ended, or this profile may no longer see its title and has left it.
            if (f.NotFound) End(null);
            return f.SignedOut || f.DeviceLocked ? null : false;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            retryAfter = TimeSpan.Zero;
            return false;
        }
        // Suspended while it was held: what it heard is read again on resuming.
        if (next is null || cancel.IsCancellationRequested) return false;
        if (after is null) Clock(next, sent, Now);
        if (!busy) Take(next);
        return true;
    }

    /// <summary>Takes the server's clock as of the round trip's midpoint, from the quickest round trip yet.</summary>
    private void Clock(WatchTogether answer, long sent, long back)
    {
        var took = back - sent;
        trip = (int)Math.Clamp(took, 0, int.MaxValue);
        if (took < 0 || took >= bestTrip || answer.ServerTimeMs is not { } server) return;
        bestTrip = took;
        offset = server - (sent + back) / 2;
    }

    /// <summary>
    /// An answer older than the one applied is dropped: polls and actions overlap, and version orders
    /// them. A change of the shared position is followed at its instant; one that leaves it is checked
    /// as the timed correction checks.
    /// </summary>
    private bool Take(WatchTogether next)
    {
        if (Stopped || next.Version < wt?.Version) return false;
        var was = wt;
        wt = next;
        if (next.Status == WatchTogetherStatus.Ended)
        {
            End(TogetherText.Ended(next, signedIn.ProfileId));
            return true;
        }
        if (was is null || next.Playing != was.Playing || next.EffectivePositionMs != was.EffectivePositionMs || next.EffectiveAtMs != was.EffectiveAtMs) Follow();
        else if (due is null) Apply(false);
        Paint(was, next);
        return true;
    }

    /// <summary>Applies the shared state at its instant, or now if that has passed; the player calls it once its stream loads.</summary>
    internal void Follow()
    {
        CancelDue();
        if (Stopped || wt is null) return;
        var wait = (wt.EffectiveAtMs ?? 0) - ServerNow;
        if (wait <= 0)
        {
            Apply();
            return;
        }
        var timer = due = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
        Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(wait), Time, timer.Token);
            if (due != timer) return;
            due = null;
            Apply();
        });
    }

    /// <summary>moved: the shared position moved, so the player goes to it at once.</summary>
    private void Apply(bool moved = true)
    {
        if (wt is null) return;
        Tick();
        if (wt.Playing == true && player.Paused)
        {
            // Catching up on one that plays with no hold: only this player waits, at the shared position, until it can play at once.
            if (wt.Hold is null && player.Loaded != Loaded.Ready)
            {
                if (!catching) Correct(true);
                catching = true;
                return;
            }
            player.Play();
        }
        else if (wt.Playing != true && !player.Paused) player.Pause();
        catching = false;
        // What the player does after a move is no lag of the last correction's.
        if (moved) aimed = false;
        Correct(moved);
        Ready();
    }

    /// <summary>Seeks to the shared position when too far off it: now at once, else once the last seek settled and the player can play.</summary>
    private void Correct(bool now = false)
    {
        if (Stopped || due is not null || busy || wt is null) return;
        // A buffering player stands still; seeking it on would drop what it is loading.
        if (!now && (catching || Now < settled || player.Loaded != Loaded.Ready)) return;
        var at = Expected();
        var off = player.PositionMs - at;
        if (!now && aimed)
        {
            lag = Math.Min(MaxLagMs, Math.Max(0, lag - off));
            aimed = false;
        }
        if (Math.Abs(off) <= Allowance) return;
        var to = at + (wt.Playing == true ? lag : 0);
        player.Seek(to);
        player.Jumped(to, off);
        aimed = wt.Playing == true;
        settled = Now + SettleMs;
    }

    /// <summary>Runs the timed correction, once a second, while the shared state plays and the clock is sampled.</summary>
    private void Tick()
    {
        if (sampled < Samples || Stopped || running is null || wt?.Playing != true)
        {
            StopTicking();
            return;
        }
        if (ticking is not null) return;
        var cancel = (ticking = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token)).Token;
        Run(async () =>
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), Time, cancel);
                Correct();
            }
        });
    }

    private void StopTicking()
    {
        ticking?.Cancel();
        ticking = null;
    }

    private void CancelDue()
    {
        due?.Cancel();
        due = null;
    }

    /// <summary>
    /// The player's loading changed: during a hold, tells the server this device's status once per
    /// change; catching up, plays once it can.
    /// </summary>
    internal void Ready()
    {
        if (Stopped || due is not null || wt is null) return;
        var hold = wt.Hold;
        if (catching && hold is null)
        {
            if (player.Loaded == Loaded.Ready) Apply();
            return;
        }
        if (hold?.Id is not { } holdId) return;
        var loaded = player.Loaded;
        var there = player.Paused && Math.Abs(player.PositionMs - (hold.PositionMs ?? 0)) <= DriftMs;
        var status = loaded == Loaded.Starting ? WatchTogetherReadinessInput_status.Starting
            : there && loaded == Loaded.Ready ? WatchTogetherReadinessInput_status.Ready
            : WatchTogetherReadinessInput_status.Buffering;
        var report = (holdId, status);
        if (told == report) return;
        told = report;
        Run(async () =>
        {
            try
            {
                var next = await signedIn.Api.WatchTogether[Id].Readiness.PutAsync(new WatchTogetherReadinessInput { HoldId = holdId, Status = status },
                    cancellationToken: stopping.Token);
                if (!busy && next is not null) Take(next);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Told again at the next answer or change.
                if (told == report) told = null;
            }
        });
    }

    /// <summary>
    /// The viewer played, paused or seeked: sent to every member, unless it only follows the shared
    /// state. A play waits for the instant every member starts at; during a hold, play and pause
    /// cancel the start, leaving all paused, and a seek waits again there.
    /// </summary>
    internal void Local()
    {
        // Paused while catching up is this player's own wait, not the viewer's pause.
        if (Stopped || running is null || busy || due is not null || wt is null || (catching && player.Paused)) return;
        var ms = player.PositionMs;
        if (wt.Hold is { } hold)
        {
            var seek = Math.Abs(ms - (hold.PositionMs ?? 0)) > SeekMs;
            if (player.Paused && !seek) return;
            player.Pause();
            Run(() => SendAsync(seek, ms));
            return;
        }
        var playing = !player.Paused;
        // A lag the drift allowance lets stand is no seek of the viewer's.
        if (playing == (wt.Playing == true) && Math.Abs(ms - Expected()) <= Math.Max(SeekMs, Allowance)) return;
        if (playing && wt.Playing != true) player.Pause();
        Run(() => SendAsync(playing, ms));
    }

    private async Task SendAsync(bool playing, long ms)
    {
        busy = true;
        var before = wt?.Version;
        try
        {
            var sent = Now;
            var next = await signedIn.Api.WatchTogether[Id].State.PutAsync(new WatchTogetherStateInput { Playing = playing, PositionMs = Math.Max(0, ms) }, q =>
            {
                q.QueryParameters.RttMs = trip;
                q.QueryParameters.Waits = true;
            }, stopping.Token);
            if (next is null) return;
            Clock(next, sent, Now);
            busy = false;
            // An answer no newer than the state held says nothing of this action; the next poll reads what the server holds.
            if (!Take(next) || next.Version <= before) return;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The next poll reads whatever the server holds; sending again at once would never stop.
            return;
        }
        finally
        {
            busy = false;
        }
        // Another action may have come in while this one was in flight.
        Local();
    }

    private void Paint(WatchTogether? was, WatchTogether now)
    {
        var me = signedIn.ProfileId;
        SyncLabel = TogetherText.SyncLabel(now, me);
        StillWatching = TogetherText.StillWatching(now, me);
        var others = TogetherText.Others(now, me);
        if (was is not null && TogetherText.Others(was, me).Where(n => !others.Contains(n)).ToList() is { Count: > 0 } gone)
        {
            left = $"{TogetherText.Names(gone)} left";
            leftNotice?.Cancel();
            var timer = leftNotice = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
            Run(async () =>
            {
                await Task.Delay(LeftFor, Time, timer.Token);
                left = null;
                Notice = Stopped || wt is null ? null : TogetherText.Paused(wt, signedIn.ProfileId);
            });
        }
        Notice = left ?? TogetherText.Paused(now, me);
        PaintWaiting(now);
    }

    /// <summary>Shown once a hold has lasted a second; ticked for everyone as all start, then gone; gone at once when the start is cancelled.</summary>
    private void PaintWaiting(WatchTogether now)
    {
        if (now.Hold is { Id: { } holdId } hold)
        {
            if (holdId != shownHold && (!ShowsWaiting || waitingDone))
            {
                waitingTimer?.Cancel();
                ShowsWaiting = false;
                waitingDone = false;
                var timer = waitingTimer = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                Run(async () =>
                {
                    await Task.Delay(WaitingAfter, Time, timer.Token);
                    ShowsWaiting = true;
                });
            }
            shownHold = holdId;
            Waiting.Patch([.. (hold.Devices ?? []).Select((d, i) => new WaitingRow(i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                TogetherText.WaitName(d), TogetherText.WaitDetails(d.Status), d.Status == WatchTogetherHoldStatus.Ready,
                d.Status is WatchTogetherHoldStatus.Starting or WatchTogetherHoldStatus.Buffering, d.Status == WatchTogetherHoldStatus.Not_responding))], r => r.Key);
            return;
        }
        shownHold = null;
        waitingTimer?.Cancel();
        if (!ShowsWaiting || waitingDone) return;
        if (now.Playing != true)
        {
            ShowsWaiting = false;
            return;
        }
        waitingDone = true;
        Waiting.Patch([.. Waiting.Select(r => r with { Details = TogetherText.WaitDetails(WatchTogetherHoldStatus.Ready), Ready = true, Busy = false, Dimmed = false })], r => r.Key);
        var done = waitingTimer = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
        Run(async () =>
        {
            await Task.Delay(TickedFor, Time, done.Token);
            ShowsWaiting = false;
            waitingDone = false;
        });
    }

    /// <summary>The chip's Leave: this device leaves and plays on alone; the rest go on in sync.</summary>
    [RelayCommand]
    private Task LeaveAsync() => QuitAsync(DeleteScopeQueryParameterType.Self);

    /// <summary>End for All: every member's player closes; the caller closes this one.</summary>
    [RelayCommand]
    private Task EndForAllAsync() => QuitAsync(DeleteScopeQueryParameterType.Everyone);

    /// <summary>Stops at once, so the ended state this causes is never taken for another's; a failed request still leaves, as the server drops a member that stops polling.</summary>
    internal async Task QuitAsync(DeleteScopeQueryParameterType scope)
    {
        if (Stopped) return;
        Stop();
        try
        {
            await signedIn.Api.WatchTogether[Id].DeleteAsync(q => q.QueryParameters.Scope = scope);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
        }
    }

    /// <summary>It ended without this device leaving, or is gone: the player closes.</summary>
    private void End(string? notice)
    {
        if (Stopped) return;
        Stop();
        player.Ended(notice);
    }

    private void Stop()
    {
        stopping.Cancel();
        running = null;
        due = null;
        ticking = null;
        SyncLabel = null;
        StillWatching = null;
        Notice = null;
        ShowsWaiting = false;
        OnPropertyChanged(nameof(InSync));
    }

    public void Dispose() => Stop();

    /// <summary>Runs work no caller awaits; a cancel ends it quietly.</summary>
    private static async void Run(Func<Task> work)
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
