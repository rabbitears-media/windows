using RabbitEars.Api;
using RabbitEars.Api.Models;

namespace RabbitEars.Core.Live;

/// <summary>
/// The server's live updates for the active profile, by long polling GET /events. A screen follows
/// only the kinds and ids it shows and reloads only what it shows; nothing here reloads anything.
/// The app starts it in the foreground and stops it in the background, signed out or locked; a
/// stopped follow continues from its last cursor, or the server answers resync.
/// </summary>
public sealed class LiveEvents(RabbitEarsApiClient api, TimeProvider? time = null)
{
    /// <summary>The later kinds this app follows besides the five every client hears.</summary>
    private static readonly EventKind[] Later = [EventKind.Library, EventKind.Household, EventKind.Progress, EventKind.Request];

    private static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(1);

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly List<Follower> followers = [];
    private readonly List<(EventKind Kind, Guid Id, DateTimeOffset Until)> holds = [];
    private CancellationTokenSource? running;
    private string? cursor;

    private readonly List<Action> resyncs = [];

    public bool Running => running is not null;

    /// <summary>Calls handle for each event of kind, until the returned handle is disposed.</summary>
    public IDisposable On(EventKind kind, Action<Event> handle)
    {
        var follower = new Follower(this, kind, handle);
        followers.Add(follower);
        return follower;
    }

    /// <summary>Calls reload when the server could not continue from the last cursor: whatever is shown reloads.</summary>
    public IDisposable OnResync(Action reload)
    {
        resyncs.Add(reload);
        return new Unfollow(() => resyncs.Remove(reload));
    }

    /// <summary>
    /// Passes over events of kind naming id for a while: the echo of a change this device just made
    /// and already shows.
    /// </summary>
    public void Hold(EventKind kind, Guid id, TimeSpan? span = null) =>
        holds.Add((kind, id, time.GetUtcNow() + (span ?? TimeSpan.FromSeconds(10))));

    public void Start()
    {
        if (running is not null) return;
        running = new CancellationTokenSource();
        _ = RunAsync(running.Token);
    }

    public void Stop()
    {
        running?.Cancel();
        running?.Dispose();
        running = null;
    }

    /// <summary>Forgets the cursor, as at a sign-out or a change of profile: the next start asks from now.</summary>
    public void Reset()
    {
        Stop();
        cursor = null;
        holds.Clear();
    }

    private async Task RunAsync(CancellationToken cancel)
    {
        var failures = 0;
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                var after = cursor;
                var page = await api.Events.GetAsync(q =>
                {
                    q.QueryParameters.After = after;
                    q.QueryParameters.Kinds = Later;
                }, cancel);
                if (cancel.IsCancellationRequested) return;
                failures = 0;
                cursor = page?.Cursor ?? cursor;
                if (page?.Resync == true && after is not null)
                    foreach (var reload in resyncs.ToArray()) reload();
                foreach (var e in page?.Events ?? []) Dispatch(e);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                failures++;
                try
                {
                    await Task.Delay(Delay(failures), time, cancel);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>A failed poll waits 1 s, then twice as long each time, at most a minute.</summary>
    internal static TimeSpan Delay(int failures) =>
        TimeSpan.FromSeconds(Math.Min(MaxDelay.TotalSeconds, Math.Pow(2, Math.Min(failures - 1, 6))));

    internal void Dispatch(Event e)
    {
        if (e.Kind is not { } kind) return;
        var now = time.GetUtcNow();
        holds.RemoveAll(h => h.Until <= now);
        if (holds.Any(h => h.Kind == kind && Names(e, h.Id))) return;
        foreach (var follower in followers.Where(f => f.Kind == kind).ToArray()) follower.Handle(e);
    }

    private static bool Names(Event e, Guid id) =>
        e.ItemId == id || e.PlaylistId == id || e.StationId == id || e.CollectionId == id
        || e.SessionId == id || e.WatchTogetherId == id || e.LibraryId == id;

    private sealed class Unfollow(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    private sealed class Follower(LiveEvents owner, EventKind kind, Action<Event> handle) : IDisposable
    {
        public EventKind Kind => kind;

        public void Handle(Event e) => handle(e);

        public void Dispose() => owner.followers.Remove(this);
    }
}
