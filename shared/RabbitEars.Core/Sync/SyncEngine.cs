using Microsoft.Data.Sqlite;
using Microsoft.Kiota.Abstractions.Serialization;
using RabbitEars.Api;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Sync;

/// <summary>A sync page that names what the replica lacks, or keys of another shape.</summary>
public sealed class MalformedPageException(string what) : Exception($"The server's sync page has {what} this build can't read.");

/// <summary>
/// Keeps the replica at the server's version. Every trigger, from a launch, a return to the
/// foreground, a reconnection or the doorbell, runs the one <see cref="CatchUpAsync"/>: it sends the
/// queue, then reads the server's changes as diff pages, or takes a whole snapshot when there is no
/// replica or the server asks for one.
/// </summary>
/// <param name="flush">
/// Sends the action queue and throws when it leaves an action unsent, so a pass never waits on a
/// queue that cannot empty.
/// </param>
/// <param name="signOut">Runs when the server no longer knows the device.</param>
public sealed class SyncEngine(Replica replica, RabbitEarsApiClient api, Func<Task> flush, Func<Task> signOut, TimeProvider? time = null)
{
    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly object gate = new();
    private readonly CancellationTokenSource stopping = new();
    private Task? pass;
    private TaskCompletionSource woken = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// The server does not sync with this build: its ranges leave out the replica's schema, or start
    /// after the replay version. The replica stays readable; nothing is sent or read again by this
    /// engine.
    /// </summary>
    public bool Unsupported { get; private set; }

    /// <summary>The ranges the server's last getSyncChanges answer gave.</summary>
    public SyncRanges? Ranges { get; private set; }

    /// <summary>
    /// The server is older than the replay version, so it refuses the queue and is what needs
    /// updating; it is still read, but a page that meets a queued change is dropped as ever.
    /// </summary>
    public bool ServerBehind => Ranges?.ApiMax is { } max && VersionMismatch.Precedes(max, ActionQueue.ReplayVersion);

    public bool Syncing
    {
        get
        {
            lock (gate) return pass is not null;
        }
    }

    /// <summary>
    /// One pass: flush, then pull until caught up. A page that meets unsent actions would overwrite
    /// their writes, so it is dropped and the pass flushes again. Calls made while a pass runs wait
    /// for that pass.
    /// </summary>
    public Task CatchUpAsync()
    {
        lock (gate) return pass ??= Task.Run(PassAsync);
    }

    /// <summary>
    /// Replaces the replica with a new snapshot; the queue is kept. Until one is adopted the old
    /// replica is read, and every catch-up takes one.
    /// </summary>
    public async Task ResetAsync()
    {
        if (!replica.IsEmpty) await replica.WriteAsync(db => (db.Execute("DELETE FROM sync_state"), ReplicaChanges.None)).ConfigureAwait(false);
        await CatchUpAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Ends every pass for good, as a session ends: one in flight abandons its request and writes
    /// nothing more. Completes once that pass has ended, so nothing of it lands after.
    /// </summary>
    public async Task StopAsync()
    {
        await stopping.CancelAsync().ConfigureAwait(false);
        Task? running;
        lock (gate) running = pass;
        if (running is null) return;
        try
        {
            await running.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // How it ended is its callers' to hear.
        }
    }

    /// <summary>Ends a failure's wait at once, as when the network returns or a flush removed actions.</summary>
    public void Wake()
    {
        lock (gate)
        {
            woken.TrySetResult();
            woken = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <summary>
    /// Catches up, then again each time the server's doorbell rings, until cancelled or unsupported.
    /// A failure, a refusal among them, is tried again after a wait that doubles up to 30 seconds,
    /// cut short by <see cref="Wake"/>. A 401 stops; one saying the server no longer knows the device
    /// signs it out first. caughtUp runs after each pass that ends.
    /// </summary>
    public async Task FollowAsync(Action? caughtUp = null, CancellationToken cancel = default)
    {
        var backoff = new Backoff();
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                await CatchUpAsync().WaitAsync(cancel).ConfigureAwait(false);
                caughtUp?.Invoke();
                if (Unsupported) return;
                // An answered poll, not the catch-up before it, resets the wait, so a failing poll backs off.
                while (!await RangAsync(cancel).ConfigureAwait(false)) backoff.Succeeded();
                backoff.Succeeded();
            }
            catch (Exception) when (cancel.IsCancellationRequested)
            {
                return;
            }
            catch (ApiFailure failure) when (failure.Status == 401)
            {
                if (failure.SignedOut) await signOut().ConfigureAwait(false);
                return;
            }
            catch (Exception)
            {
                await PauseAsync(backoff.Failed(), cancel).ConfigureAwait(false);
            }
        }
    }

    private async Task PassAsync()
    {
        try
        {
            while (!Unsupported && !stopping.IsCancellationRequested)
            {
                await flush().ConfigureAwait(false);
                // A server behind refuses the queue, which flushing again cannot empty.
                if (await PullAsync().ConfigureAwait(false) || ServerBehind) break;
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // Stopped: nothing more of the pass lands.
        }
        finally
        {
            lock (gate) pass = null;
        }
    }

    /// <summary>True once caught up or unsupported; false when a page met unsent actions.</summary>
    private async Task<bool> PullAsync()
    {
        while (true)
        {
            var held = await HeldAsync().ConfigureAwait(false);
            var page = await api.Sync.Changes.GetAsync(q =>
            {
                q.QueryParameters.Schema = (int)held.Schema;
                q.QueryParameters.AfterVersion = held.Version;
                q.QueryParameters.After = held.Cursor;
            }, stopping.Token).ConfigureAwait(false) ?? throw new MalformedPageException("no answer");
            stopping.Token.ThrowIfCancellationRequested();
            Ranges = page.Ranges ?? throw new MalformedPageException("no ranges");
            if (page.Mode == SyncChanges_mode.Unsupported || !Supports(page.Ranges, held.Schema))
            {
                Unsupported = true;
                return true;
            }
            if (page.Mode == SyncChanges_mode.Snapshot)
            {
                await AdoptAsync(held.Schema).ConfigureAwait(false);
                continue;
            }
            if (page.Version is not { } version) throw new MalformedPageException("a diff without a version");
            if (!await replica.WriteAsync(db => Apply(page, version, time.GetUtcNow(), db)).ConfigureAwait(false)) return false;
            if (page.Cursor is null) return true;
        }
    }

    /// <summary>The schema to ask in, and the version and cursor the replica holds; no version once reset, and none without a replica.</summary>
    private sealed record Held(long Schema = Replica.SchemaMax, long? Version = null, string? Cursor = null);

    private async Task<Held> HeldAsync()
    {
        try
        {
            return await replica.ReadAsync(db =>
            {
                var state = db.Rows("SELECT version, cursor FROM sync_state", r => (Version: r.GetInt64(0), Cursor: r.IsDBNull(1) ? null : r.GetString(1)));
                var schema = db.Long("SELECT schema FROM replica_meta") ?? Replica.SchemaMax;
                return state.Count == 0 ? new Held(schema) : new Held(schema, state[0].Version, state[0].Cursor);
            }).ConfigureAwait(false);
        }
        catch (ReplicaException e) when (e.Failure == ReplicaFailure.Empty)
        {
            return new Held();
        }
    }

    private async Task<bool> RangAsync(CancellationToken cancel)
    {
        if ((await HeldAsync().ConfigureAwait(false)).Version is not { } version) return true;
        var bell = await api.Sync.Version.GetAsync(q => q.QueryParameters.AfterVersion = version, cancel).ConfigureAwait(false);
        return bell?.Changed == true;
    }

    private async Task PauseAsync(TimeSpan wait, CancellationToken cancel)
    {
        Task woke;
        lock (gate) woke = woken.Task;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        await Task.WhenAny(Task.Delay(wait, time, stop.Token), woke.WaitAsync(stop.Token)).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
    }

    private static bool Supports(SyncRanges ranges, long schema) =>
        ranges is { SchemaMin: { } min, SchemaMax: { } max, ApiMin: { } apiMin }
            ? min <= schema && schema <= max && !VersionMismatch.Precedes(ActionQueue.ReplayVersion, apiMin)
            : throw new MalformedPageException("incomplete ranges");

    /// <summary>Streams a snapshot into the replica's folder and adopts it; a failed download leaves no file behind.</summary>
    private async Task AdoptAsync(long schema)
    {
        var file = replica.PartFile();
        try
        {
            await using var body = await api.Sync.Snapshot.GetAsync(q => q.QueryParameters.Schema = (int)schema, stopping.Token).ConfigureAwait(false)
                ?? throw new MalformedPageException("no snapshot");
            await using var part = File.Create(file);
            await body.CopyToAsync(part, stopping.Token).ConfigureAwait(false);
            stopping.Token.ThrowIfCancellationRequested();
        }
        catch
        {
            File.Delete(file);
            throw;
        }
        await Task.Run(() => replica.Adopt(file)).ConfigureAwait(false);
    }

    /// <summary>
    /// Applies a diff page whole with the sync state it leads to, or nothing: false, writing nothing,
    /// while changes wait in the queue. Reports each row the page changed by its whole key; a row
    /// equal to the one stored, or a tombstone of one not held, changes nothing. The last page of a
    /// pass, without a cursor, keeps now as when the replica caught up.
    /// </summary>
    internal static (bool, ReplicaChanges) Apply(SyncChanges page, long version, DateTimeOffset now, SqliteConnection db)
    {
        if (db.Long(ActionQueue.ChangesQueued) != 0) return (false, ReplicaChanges.None);
        var changes = new ReplicaChanges();
        foreach (var table in page.Tables ?? []) Upsert(table, db, changes);
        foreach (var tombstones in page.Tombstones ?? [])
        {
            if (tombstones.Table is not { } name || Shape(name, db) is not { } shape) continue;
            using var delete = db.Command($"DELETE FROM {Quote(ReplicaPeople.Stored(name))} WHERE "
                + string.Join(" AND ", shape.Key.Select((k, i) => $"{Quote(k)} = ?{i + 1}")));
            foreach (var parts in Rows(tombstones.Keys))
            {
                if (parts.Count != shape.Key.Count) throw new MalformedPageException($"a key of {name}");
                var values = parts.Zip(shape.Key, (part, key) => Cell(part, shape.Columns[key])).ToList();
                Sql.Bind(delete, values);
                if (delete.ExecuteNonQuery() > 0) changes.Add(name, Key(values));
            }
        }
        ReplicaSearch.Update(db, changes.FirstParts);
        db.Execute("UPDATE sync_state SET version = ?1, cursor = ?2", version, page.Cursor);
        if (page.Cursor is null) db.Execute("UPDATE sync_state SET synced_at = ?1", now.ToUnixTimeMilliseconds());
        return (true, changes);
    }

    /// <summary>
    /// Writes table's rows over the replica's, adding the keys of those that changed. A newer
    /// server's table or column, which nothing here reads, is passed over.
    /// </summary>
    private static void Upsert(SyncTable table, SqliteConnection db, ReplicaChanges changes)
    {
        if (table.Name is not { } name || Shape(name, db) is not { } shape) return;
        var columns = table.Columns ?? [];
        var held = Enumerable.Range(0, columns.Count).Where(i => shape.Columns.ContainsKey(columns[i])).ToList();
        var names = held.Select(i => columns[i]).ToList();
        var at = shape.Key.Select(k => names.IndexOf(k)).ToList();
        if (at.Contains(-1)) throw new MalformedPageException($"columns {string.Join(", ", columns)} of {name}");
        var rest = names.Where(n => !shape.Key.Contains(n)).ToList();
        var stored = Quote(ReplicaPeople.Stored(name));
        var update = rest.Count == 0
            ? "NOTHING"
            : $"UPDATE SET {string.Join(", ", rest.Select(n => $"{Quote(n)} = excluded.{Quote(n)}"))} "
                + $"WHERE ({string.Join(", ", rest.Select(n => $"{stored}.{Quote(n)}"))}) IS NOT ({string.Join(", ", rest.Select(n => $"excluded.{Quote(n)}"))})";
        using var insert = db.Command($"INSERT INTO {stored} ({string.Join(", ", names.Select(Quote))}) VALUES ({Sql.Marks(names.Count)}) "
            + $"ON CONFLICT ({string.Join(", ", shape.Key.Select(Quote))}) DO {update}");
        foreach (var row in Rows(table.Rows))
        {
            if (row.Count != columns.Count) throw new MalformedPageException($"a row of {name}");
            var values = held.Select(i => Cell(row[i], shape.Columns[columns[i]])).ToList();
            Sql.Bind(insert, values);
            if (insert.ExecuteNonQuery() > 0) changes.Add(name, Key(at.Select(i => values[i])));
        }
    }

    /// <summary>
    /// touched, an action's rows, by the keys a page names them by: each part as its column is
    /// declared, an id as a <see cref="Guid"/>. A row of a table the replica lacks, which nothing
    /// reads, is passed over.
    /// </summary>
    internal static ReplicaChanges Changes(IEnumerable<SyncTouched> touched, SqliteConnection db)
    {
        var changes = new ReplicaChanges();
        foreach (var row in touched)
        {
            if (row.Table is not { } name || row.Key is not { } key || Shape(name, db) is not { } shape || key.Count != shape.Key.Count) continue;
            changes.Add(name, Key(key.Zip(shape.Key, (part, column) => Cell(part, shape.Columns[column]))));
        }
        return changes;
    }

    /// <summary>
    /// A synced table's columns with their declared types, and its primary key in key order, as the
    /// replica file declares them, a people table's under its private name; null for a table it
    /// lacks or a <see cref="Replica.Retired"/> one. Views and the replica's own bookkeeping have no
    /// key here, so a page cannot write them; the queue's tables are not the replica file's.
    /// </summary>
    private static (Dictionary<string, string> Columns, List<string> Key)? Shape(string table, SqliteConnection db)
    {
        if (Replica.Retired.Contains(table)) return null;
        var columns = db.Rows("SELECT name, pk, type FROM pragma_table_info(?1, 'main')",
            r => (Name: r.GetString(0), Pk: r.GetInt64(1), Type: r.GetString(2)), ReplicaPeople.Stored(table));
        if (columns.Count == 0) return null;
        var key = columns.Where(c => c.Pk > 0).OrderBy(c => c.Pk).Select(c => c.Name).ToList();
        if (key.Count == 0) throw new MalformedPageException($"the table {table}");
        return (columns.ToDictionary(c => c.Name, c => c.Type), key);
    }

    /// <summary>
    /// The value of a JSON cell of a column declared declared: every BLOB column holds an id, which
    /// arrives as its string and is kept as a <see cref="Guid"/>, stored as its 16 bytes, as a text
    /// id there would match no join; else an integer, a real, text or null. A boolean is refused.
    /// </summary>
    internal static object? Cell(UntypedNode? cell, string declared)
    {
        if (string.Equals(declared, "BLOB", StringComparison.OrdinalIgnoreCase))
            return cell switch
            {
                null or UntypedNull => null,
                UntypedString text when Sql.ParseId(text.GetValue() ?? "") is { } id => id,
                UntypedString text => throw new MalformedPageException($"an id {text.GetValue()}"),
                _ => throw new MalformedPageException("an id that is not a string"),
            };
        return cell switch
        {
            null or UntypedNull => null,
            UntypedInteger n => (long)n.GetValue(),
            UntypedLong n => n.GetValue(),
            UntypedDouble n => n.GetValue(),
            UntypedFloat n => (double)n.GetValue(),
            UntypedDecimal n => decimal.IsInteger(n.GetValue()) && n.GetValue() is >= long.MinValue and <= long.MaxValue ? (long)n.GetValue() : (double)n.GetValue(),
            UntypedString text => text.GetValue(),
            _ => throw new MalformedPageException("a cell that is not a scalar"),
        };
    }

    private static RowKey Key(IEnumerable<object?> parts) => new([.. parts.Select(p => p ?? throw new MalformedPageException("a key with a null part"))]);

    /// <summary>A JSON array of arrays, as a page's rows and tombstones' keys are.</summary>
    private static List<List<UntypedNode>> Rows(UntypedNode? node) => node switch
    {
        null or UntypedNull => [],
        UntypedArray rows => [.. rows.GetValue().Select(row => row is UntypedArray parts ? parts.GetValue().ToList() : throw new MalformedPageException("a row that is not an array"))],
        _ => throw new MalformedPageException("rows that are not an array"),
    };

    private static string Quote(string name) => $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}
