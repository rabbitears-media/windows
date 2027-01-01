using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Stations;

/// <summary>What the station screens share in reading the replica and following the clock.</summary>
internal static class StationReads
{
    /// <summary>Reads the replica, off the caller's thread; nothing before its first snapshot.</summary>
    public static async Task<T?> ReadAsync<T>(SignedIn signedIn, Func<SqliteConnection, T> read)
    {
        try
        {
            return await signedIn.Sync.Replica.ReadAsync(read);
        }
        catch (ReplicaException e) when (e.Failure == ReplicaFailure.Empty)
        {
            return default;
        }
    }

    /// <summary>
    /// <see cref="EntryAdd.AddAsync"/> into a station's playlist. It goes to the server itself, so
    /// what is queued goes first, which may be the station's making.
    /// </summary>
    public static async Task<IReadOnlyList<EditionChoice>?> AddAsync(SignedIn signedIn, Guid playlist, AddTarget target)
    {
        await signedIn.Sync.Queue.FlushAsync();
        return await EntryAdd.AddAsync(signedIn, playlist, target);
    }

    /// <summary>The station as the profile sees it now; null when it may not, or before the first snapshot.</summary>
    public static Task<Station?> StationAsync(SignedIn signedIn, Guid id) =>
        ReadAsync(signedIn, db => StationRows.Get(db, signedIn.ProfileId, id, signedIn.Time.GetUtcNow(), signedIn.ServerZone));
}

/// <summary>
/// One wait to the soonest moment a program starts or ends, which moves what is on with no commit.
/// Each <see cref="Arm"/> replaces the wait before it.
/// </summary>
internal sealed class ProgramWake(TimeProvider time, Action woke) : IDisposable
{
    private CancellationTokenSource? waiting;

    public void Arm(IEnumerable<StationOnAir?> onAirs)
    {
        Stop();
        var now = time.GetUtcNow();
        var soonest = onAirs.OfType<StationOnAir>()
            .SelectMany(o => new[] { o.Now?.StartsAt, o.Now?.EndsAt, o.Next?.StartsAt, o.Next?.EndsAt })
            .OfType<DateTimeOffset>().Where(t => t > now).Order().Cast<DateTimeOffset?>().FirstOrDefault();
        if (soonest is not { } at) return;
        _ = WaitAsync(at - now, (waiting = new CancellationTokenSource()).Token);
    }

    public void Stop()
    {
        waiting?.Cancel();
        waiting?.Dispose();
        waiting = null;
    }

    public void Dispose() => Stop();

    // Started from a screen's load, so the wake runs on the screen's own context.
    private async Task WaitAsync(TimeSpan wait, CancellationToken cancel)
    {
        try
        {
            await Task.Delay(wait, time, cancel);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        woke();
    }
}
