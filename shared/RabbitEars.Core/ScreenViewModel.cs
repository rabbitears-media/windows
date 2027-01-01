using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Live;
using RabbitEars.Core.Server;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core;

/// <summary>
/// A screen's view model. It loads when first shown. A change it follows reloads it at once while
/// it is shown, else once it is shown again, never while hidden. A reload keeps what is shown and
/// shows no spinner. Changes that arrive during a reload make one more reload after it, not one each.
/// </summary>
public abstract partial class ScreenViewModel : ObservableObject, IDisposable
{
    private readonly List<IDisposable> follows = [];
    private CancellationTokenSource? loading;
    private bool loaded;
    private bool stale;
    private bool reloading;
    private bool pending;

    /// <summary>The first load is under way; a reload never sets it.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Why the last load failed, as a person reads it; null after one that succeeds.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    public bool IsShown { get; private set; }

    public virtual Task AppearAsync()
    {
        IsShown = true;
        if (loaded && !stale) return Task.CompletedTask;
        return ReloadAsync();
    }

    public virtual void Disappear() => IsShown = false;

    /// <summary>Loads again now, as Retry does.</summary>
    public async Task ReloadAsync()
    {
        stale = false;
        reloading = true;
        loading?.Cancel();
        var cancel = (loading = new CancellationTokenSource()).Token;
        IsLoading = !loaded;
        try
        {
            await LoadAsync(cancel);
            if (cancel.IsCancellationRequested) return;
            loaded = true;
            Error = null;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            // A reload that fails keeps what the last load showed.
            if (!loaded) Error = Describe(e);
        }
        finally
        {
            if (!cancel.IsCancellationRequested) IsLoading = false;
        }
        if (cancel.IsCancellationRequested) return;
        reloading = false;
        if (!pending) return;
        pending = false;
        if (IsShown) await ReloadAsync();
        else stale = true;
    }

    /// <summary>Something this screen shows changed: reload now if shown, else when next shown.</summary>
    protected void Changed()
    {
        if (!IsShown) stale = true;
        else if (reloading) pending = true;
        else _ = ReloadAsync();
    }

    /// <summary>Keeps a follow (a live-events subscription) until the screen is disposed.</summary>
    protected void Follow(IDisposable follow) => follows.Add(follow);

    /// <summary>
    /// Reloads this screen (as <see cref="Changed"/>) for each event of kind that applies to what it
    /// shows, and when the server asks every client to resync.
    /// </summary>
    protected void FollowLive(LiveEvents live, EventKind kind, Func<Event, bool> applies)
    {
        Follow(live.On(kind, e =>
        {
            if (applies(e)) Changed();
        }));
        Follow(live.OnResync(Changed));
    }

    /// <summary>
    /// Reloads this screen (as <see cref="Changed"/>) for each commit to the replica in group that
    /// applies to what it shows: a change names every row of the group, or the rows it changed
    /// (<see cref="ReplicaChange.Rows"/>), so a screen can pass over one that names none of its own.
    /// </summary>
    protected void FollowReplica(Replica replica, ReplicaGroup group, Func<ReplicaChange, bool>? applies = null) =>
        Follow(replica.OnChange(c =>
        {
            if (c.Group == group && (c.Rows is null || applies?.Invoke(c) != false)) Changed();
        }));

    /// <summary>
    /// As <see cref="FollowReplica"/> for a group that changes often and whose every change may
    /// move this screen (a watch mark counted into a total): a reload follows a change at once when
    /// none did within <paramref name="gap"/>, else one reload waits out the rest of the gap for all
    /// that came; only those for which <paramref name="applies"/> holds count.
    /// </summary>
    protected void FollowReplicaPaced(Replica replica, ReplicaGroup group, TimeSpan gap, TimeProvider time, Func<ReplicaChange, bool>? applies = null)
    {
        var gate = new object();
        DateTimeOffset? last = null;
        ITimer? waiting = null;
        var context = SynchronizationContext.Current;
        Follow(replica.OnChange(c =>
        {
            if (c.Group != group || applies?.Invoke(c) == false) return;
            lock (gate)
            {
                if (waiting is not null) return;
                var wait = last is { } at ? at + gap - time.GetUtcNow() : TimeSpan.Zero;
                if (wait > TimeSpan.Zero)
                {
                    waiting = time.CreateTimer(_ =>
                    {
                        lock (gate)
                        {
                            waiting?.Dispose();
                            waiting = null;
                            last = time.GetUtcNow();
                        }
                        if (context is null) Changed();
                        else context.Post(_ => Changed(), null);
                    }, null, wait, Timeout.InfiniteTimeSpan);
                    return;
                }
                last = time.GetUtcNow();
            }
            Changed();
        }));
        Follow(new Waiting(() =>
        {
            lock (gate)
            {
                waiting?.Dispose();
                waiting = null;
            }
        }));
    }

    private sealed class Waiting(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }

    protected abstract Task LoadAsync(CancellationToken cancel);

    /// <summary>Whether choosing card plays it here (see <see cref="PlayChosen"/>) rather than opening its route.</summary>
    public virtual bool Plays(Card card) => false;

    /// <summary>Plays a chosen card that <see cref="Plays"/> says this screen plays.</summary>
    public virtual void PlayChosen(Card card)
    {
    }

    /// <summary>A failure as the screen says it.</summary>
    public static string Describe(Exception e) => e switch
    {
        Session.Shown shown => shown.Message,
        ApiFailure { Code: not null } f => f.Message,
        ApiFailure f => $"The server answered {f.Status}.",
        HttpRequestException or TimeoutException or TaskCanceledException => "The server didn’t answer. Check your connection and try again.",
        _ => "Something went wrong. Try again.",
    };

    public virtual void Dispose()
    {
        loading?.Cancel();
        foreach (var follow in follows) follow.Dispose();
        follows.Clear();
        GC.SuppressFinalize(this);
    }
}
