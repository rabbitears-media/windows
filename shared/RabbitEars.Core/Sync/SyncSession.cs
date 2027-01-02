using System.Net.NetworkInformation;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Sync;

/// <summary>
/// The replica of the signed-in server, the queue of this device's actions on it and the engine
/// that keeps it in step, from sign-in to sign-out. It catches up once off the way in; the app
/// starts its follow loop in the foreground and stops it in the background, as it does live
/// events. Screens read <see cref="Replica"/>, follow its <see cref="Replica.OnChange"/> and write
/// through <see cref="Queue"/>; values kept for a launch without the server, as Me, go in
/// <see cref="Replica.Keep"/>. A queue found damaged at open, and emptied, is
/// <see cref="Replica.LostActions"/>, which the person is told of as "Some changes made offline
/// were lost."
/// </summary>
public sealed class SyncSession
{
    /// <summary>The longest a sign-out waits for the queue to reach the server.</summary>
    internal static readonly TimeSpan LastFlush = TimeSpan.FromSeconds(3);

    /// <summary>Replay rejection codes that mean this build sent what the server never takes.</summary>
    private static readonly HashSet<string> ClientBugs = ["not_replayable", "bad_request"];

    private readonly TimeProvider time;
    private readonly SynchronizationContext? context = SynchronizationContext.Current;
    private readonly object gate = new();
    private CancellationTokenSource? following;
    private bool unsupportedOnce;
    private bool told;

    private SyncSession(Replica replica, bool outdated, ServerConnection connection, ErrorReporter reporter, Func<Task> signOut, TimeProvider? time, Func<ServerFeatures>? features)
    {
        this.time = time ?? TimeProvider.System;
        Replica = replica;
        Outdated = outdated;
        Queue = new ActionQueue(replica, connection,
            notice: (operation, code) =>
            {
                if (code is not null && ClientBugs.Contains(code)) reporter.Report("sync.replay", $"{operation} was rejected as {code}");
                Say(Rejected(operation));
            },
            afterFlush: () => Engine?.Wake(), time: time, features: features);
        Engine = new SyncEngine(replica, connection.Api, FlushAsync, signOut, time);
        Started = Task.Run(async () =>
        {
            if (await replica.DropDamagedAsync().ConfigureAwait(false)) reporter.Report("launch.replica", "The replica failed its check.");
            try
            {
                await Engine.CatchUpAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The follow loop tries again.
            }
            Check();
        });
    }

    public Replica Replica { get; }

    public ActionQueue Queue { get; }

    public SyncEngine Engine { get; }

    /// <summary>The replica kept lacked what this build reads and was dropped at open; a snapshot replaces it.</summary>
    public bool Outdated { get; }

    /// <summary>The check and first catch-up begun off the way in.</summary>
    public Task Started { get; }

    /// <summary>A line the person reads, raised on the context the session was opened on: a change the server refused, changes lost, an update needed.</summary>
    public event Action<string>? Said;

    /// <summary>
    /// Opens the replica in folder off the caller's thread, as a launch waits on it: one that does
    /// not open stays empty, and every read finds nothing until a snapshot; why goes to reporter.
    /// </summary>
    public static async Task<SyncSession> OpenAsync(string folder, ServerConnection connection, ErrorReporter reporter, Func<Task> signOut, TimeProvider? time = null, Func<ServerFeatures>? features = null)
    {
        var (replica, unopened, outdated) = await Task.Run(() =>
        {
            var replica = new Replica(folder, time);
            string? unopened = null;
            try
            {
                replica.Open();
            }
            catch (Exception e)
            {
                unopened = $"{e.GetType().Name}: {e.Message}";
            }
            return (replica, unopened ?? replica.Unopened, replica.DropOutdated());
        }).ConfigureAwait(true);
        if (unopened is not null) reporter.Report("launch.replica", "The replica failed to open.", unopened);
        return new SyncSession(replica, outdated, connection, reporter, signOut, time, features);
    }

    /// <summary>Raised when <see cref="Start"/> begins following, as on the app's return to the foreground.</summary>
    public event Action? Foregrounded;

    /// <summary>Follows the server's changes, as the app does in the foreground; the network coming back ends a failure's wait.</summary>
    public void Start()
    {
        CancellationTokenSource cancel;
        lock (gate)
        {
            if (following is not null) return;
            following = cancel = new CancellationTokenSource();
        }
        NetworkChange.NetworkAvailabilityChanged += NetworkChanged;
        _ = FollowAsync(cancel);
        Foregrounded?.Invoke();
    }

    /// <summary>Stops following, as in the background; nothing runs until the next <see cref="Start"/>.</summary>
    public void Stop()
    {
        lock (gate)
        {
            following?.Cancel();
            following = null;
        }
        NetworkChange.NetworkAvailabilityChanged -= NetworkChanged;
    }

    /// <summary>
    /// Stops syncing and closes the replica, keeping its files for the next session. wipe, for a
    /// replica no longer this device's, first gives the queue <see cref="LastFlush"/> to reach the
    /// server unless not to flush, then deletes the replica and whatever is still unsent. From the
    /// call on, a pass in flight writes and sends nothing more, and neither does the queue after its
    /// last flush; their work ends before the replica closes, waited for <see cref="LastFlush"/> at
    /// most.
    /// </summary>
    public async Task EndAsync(bool wipe, bool flush = true)
    {
        Stop();
        var last = wipe && flush && !Replica.IsEmpty;
        try
        {
            await Task.WhenAll(Engine.StopAsync(), last ? LastFlushAsync() : Queue.StopAsync()).WaitAsync(LastFlush, time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // What the last flush leaves stays unsent.
        }
        _ = Queue.StopAsync();
        if (!wipe)
        {
            Replica.Close();
            return;
        }
        await Task.Run(Replica.Wipe).ConfigureAwait(false);
    }

    private async Task LastFlushAsync()
    {
        await Queue.FlushAsync().ConfigureAwait(false);
        await Queue.StopAsync().ConfigureAwait(false);
    }

    /// <summary>The line a person reads when the server refused one of their changes.</summary>
    internal static string Rejected(string operation)
    {
        (string Part, string Thing)[] named =
        [
            ("Share", "a playlist share"), ("Playlist", "a playlist"), ("Collection", "a collection"), ("Station", "a station"),
            ("WatchState", "watch progress"), ("Kids", "a kids’ content setting"), ("recordPlay", "a play"),
            ("Preferences", "profile settings"), ("Favorite", "a favorite"),
        ];
        return $"Couldn’t save {named.FirstOrDefault(n => operation.Contains(n.Part, StringComparison.Ordinal)).Thing ?? "a change"}.";
    }

    private async Task FollowAsync(CancellationTokenSource cancel)
    {
        await Engine.FollowAsync(Check, cancel.Token).ConfigureAwait(false);
        Check();
        // Refused or unsupported: the next start tries again.
        lock (gate)
            if (following == cancel) following = null;
        cancel.Dispose();
    }

    private void NetworkChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable) Engine.Wake();
    }

    /// <summary>
    /// The queue for a pass: an action unsent fails the pass, so it never waits on a queue that
    /// cannot empty. A server behind the replay version refuses the queue; the first pass that
    /// meets it reads on, to learn whose version is behind, and later ones fail and back off.
    /// </summary>
    private async Task FlushAsync()
    {
        // No replica yet to send against: the snapshot comes first.
        if (Replica.IsEmpty) return;
        switch (await Queue.FlushAsync().ConfigureAwait(false))
        {
            case FlushResult.Done:
                return;
            case FlushResult.Refused:
                throw Queue.Refusal!;
            case FlushResult.Unsupported when !unsupportedOnce:
                unsupportedOnce = true;
                return;
            case FlushResult.Unsupported:
                // A server older than this build serves its replica but replays none of its actions;
                // the pull between has read the ranges that say which side is older.
                Tell();
                throw new HttpRequestException(HttpRequestError.ConnectionError, "Actions wait unsent.");
            default:
                throw new HttpRequestException(HttpRequestError.ConnectionError, "Actions wait unsent.");
        }
    }

    private void Check()
    {
        if (Engine.Unsupported) Tell();
    }

    /// <summary>Says once which side to update: the server when it is the older.</summary>
    private void Tell()
    {
        lock (gate)
        {
            if (told) return;
            told = true;
        }
        if (Engine.ServerBehind)
        {
            Say("Update the Rabbit Ears server to keep this device in sync.");
            return;
        }
        var versions = Engine.Ranges?.ApiMax is { } server ? $" The server runs Rabbit Ears {server}; this app was built for {ClientInfo.ApiVersion}." : "";
        Say("Update this app to keep this device in sync." + versions);
    }

    private void Say(string line)
    {
        if (context is null) Said?.Invoke(line);
        else context.Post(_ => Said?.Invoke(line), null);
    }
}
