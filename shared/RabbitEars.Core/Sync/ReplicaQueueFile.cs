using Microsoft.Data.Sqlite;

namespace RabbitEars.Core.Sync;

public sealed partial class Replica
{
    /// <summary>
    /// Foreign keys are off on every connection, so an action's touched keys are deleted with it by
    /// hand. `at` is a UTC instant in Unix milliseconds; key parts keep the type each was stored
    /// with: an id as its text, an integer as one.
    /// </summary>
    internal const string QueueSchema = """
        CREATE TABLE IF NOT EXISTS action (
            seq INTEGER PRIMARY KEY AUTOINCREMENT,
            uuid TEXT NOT NULL UNIQUE,
            operation_id TEXT NOT NULL,
            method TEXT NOT NULL,
            path TEXT NOT NULL,
            body BLOB,
            profile_id BLOB NOT NULL,
            at INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS action_touch (
            action INTEGER NOT NULL,
            table_name TEXT NOT NULL,
            key1 NOT NULL,
            key2,
            key3
        );
        CREATE INDEX IF NOT EXISTS action_touch_action ON action_touch(action);
        CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value);
        """;

    private static readonly object KeepGate = new();

    /// <summary>
    /// Every replica's kept values are written in the order kept, off the caller's thread, which a
    /// writer of the replica holding the queue's lock would otherwise stall for seconds.
    /// </summary>
    private static Task keeping = Task.CompletedTask;

    /// <summary>Values kept but not yet written, by queue file and key, which <see cref="Kept"/> reads first.</summary>
    private static readonly Dictionary<string, Dictionary<string, byte[]>> Unwritten = [];

    /// <summary>
    /// A value kept in the queue's meta by key, as the last launch's Me, which outlives every
    /// snapshot, for reading before there is one; null when none or unreadable.
    /// </summary>
    public byte[]? Kept(string key)
    {
        var path = QueuePath;
        lock (KeepGate)
            if (Unwritten.TryGetValue(path, out var values) && values.TryGetValue(key, out var value)) return value;
        try
        {
            using var db = Sql.Connect(path);
            return db.Rows("SELECT value FROM meta WHERE key = ?1", r => r.GetValue(0) as byte[], key).FirstOrDefault();
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    /// <summary>Best effort, once opened; <see cref="Kept"/> reads it at once.</summary>
    public void Keep(string key, byte[] value)
    {
        var path = QueuePath;
        lock (KeepGate)
        {
            if (!Unwritten.TryGetValue(path, out var values)) Unwritten[path] = values = [];
            values[key] = value;
            keeping = keeping.ContinueWith(_ => Write(path, key, value), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private static void Write(string path, string key, byte[] value)
    {
        try
        {
            using var db = Sql.Connect(path);
            db.Execute("INSERT INTO meta VALUES (?1, ?2) ON CONFLICT (key) DO UPDATE SET value = excluded.value", key, value);
        }
        catch (SqliteException)
        {
            // Best effort: a queue wiped or not yet opened keeps nothing.
        }
        lock (KeepGate)
        {
            // A later value of the key stays until its own write.
            if (Unwritten.TryGetValue(path, out var values) && values.TryGetValue(key, out var held) && held == value) values.Remove(key);
        }
    }
}
