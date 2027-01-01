using Microsoft.Data.Sqlite;

namespace RabbitEars.Core.Sync;

/// <summary>Why a replica or a snapshot did not open.</summary>
public enum ReplicaFailure
{
    /// <summary>No replica yet; one comes with a snapshot.</summary>
    Empty,

    Damaged,

    /// <summary>A sync schema this build does not read.</summary>
    Unsupported,
}

public sealed class ReplicaException(ReplicaFailure failure, long? schema = null)
    : Exception(failure == ReplicaFailure.Unsupported ? $"The replica is in sync schema {schema}, which this build does not read." : $"The replica is {failure.ToString().ToLowerInvariant()}.")
{
    public ReplicaFailure Failure { get; } = failure;

    public long? Schema { get; } = schema;
}

/// <summary>A replica's last catch-up: At, or none kept.</summary>
public sealed record LastSync(DateTimeOffset? At);

/// <summary>
/// This device's copy of what the server lets its household see: a SQLite file the server builds
/// and sends whole, replaced whole by the next snapshot. The actions not yet sent live in a file
/// apart, attached to every connection as `queue`, so they outlive each replacement. The folder
/// holds `current`, naming the replica file, the replica `replica-&lt;version&gt;-&lt;uuid&gt;.sqlite`,
/// `queue.sqlite` and snapshot downloads `&lt;uuid&gt;.part`.
/// </summary>
public sealed partial class Replica(string folder, TimeProvider? time = null) : IDisposable
{
    /// <summary>The sync schemas this build reads.</summary>
    public const long SchemaMin = 1, SchemaMax = 1;

    /// <summary>
    /// Names of <see cref="ReplicaShipped"/> that nothing here reads: a replica may hold each as a
    /// table or a view or lack it, and a page's rows for one are passed over.
    /// </summary>
    internal static readonly IReadOnlySet<string> Retired = new HashSet<string> { "shown_credit" };

    /// <summary>
    /// The replica's record of the last action applied to it, written in the action's transaction.
    /// The replica and the queue commit apart, so a crash can keep a change whose action the queue
    /// lost; such a replica fails its check at open, for a fresh snapshot. An action kept without its
    /// change is sent, and catch-up brings the change.
    /// </summary>
    internal const string AppliedTable = "action_applied";

    /// <summary>The size each write-ahead log is cut back to once checkpointed.</summary>
    internal const int WalSizeLimit = 4 << 20;

    internal const string QueueName = "queue.sqlite";
    private const string PointerName = "current";

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly object gate = new();
    private readonly List<Follower> followers = [];
    private readonly PlaybackEcho echo = new();
    private ReplicaFile? file;
    private string? name;
    private Guid? viewer;

    public string Folder { get; } = folder;

    internal string QueuePath => Path.Combine(Folder, QueueName);

    private string Pointer => Path.Combine(Folder, PointerName);

    public bool IsEmpty
    {
        get
        {
            lock (gate) return file is null;
        }
    }

    /// <summary>
    /// The profile the people views show people to; null shows the household's own profiles alone.
    /// A change moves every group.
    /// </summary>
    public Guid? Viewer
    {
        get
        {
            lock (gate) return viewer;
        }
        set
        {
            lock (gate)
            {
                if (viewer == value) return;
                viewer = value;
            }
            Emit(ReplicaChanges.Everything);
        }
    }

    /// <summary>The queue was damaged at the last open and replaced by an empty one.</summary>
    public bool LostActions { get; private set; }

    /// <summary>Why the replica `current` named failed to open at the last open, when it did; it was deleted.</summary>
    public string? Unopened { get; private set; }

    /// <summary>A file to download a snapshot into; one left behind is deleted at the next open.</summary>
    public string PartFile() => Path.Combine(Folder, $"{Guid.NewGuid()}.part");

    /// <summary>
    /// Opens the replica `current` names. Every other file but the queue is deleted, and so is a
    /// replica that is missing, unreadable or fails its check, leaving the store empty until a
    /// snapshot. Reads the queue whole, so not on the UI's thread.
    /// </summary>
    public void Open()
    {
        Directory.CreateDirectory(Folder);
        var lost = false;
        try
        {
            OpenQueue();
        }
        catch (Exception e) when (IsCorrupt(e))
        {
            Remove(n => n.StartsWith(QueueName, StringComparison.Ordinal));
            OpenQueue();
            lost = true;
        }
        var named = File.Exists(Pointer) ? File.ReadAllText(Pointer).Trim() : null;
        Exception? failure = null;
        var moved = false;
        ReplicaFile? opened = null;
        if (named is not null)
        {
            try
            {
                opened = Checked(named, out moved);
            }
            catch (Exception e)
            {
                failure = e;
            }
        }
        var kept = opened is null ? null : named;
        Remove(n => !n.StartsWith(QueueName, StringComparison.Ordinal) && !(kept is not null && (n.StartsWith(kept, StringComparison.Ordinal) || n == PointerName)));
        Install(opened, kept);
        LostActions = lost;
        Unopened = failure is null ? null : $"{failure.GetType().Name}: {failure.Message}";
        if (moved) Emit(ReplicaChanges.Everything);
    }

    /// <summary>
    /// Closes and deletes a replica that lacks a table or view of <see cref="ReplicaShipped"/> not
    /// <see cref="Retired"/>, or a column of one, keeping the queue, so the store is empty until a snapshot; a view that no
    /// longer prepares counts as lacking. True when it did. For between <see cref="Open"/> and the
    /// first read.
    /// </summary>
    public bool DropOutdated()
    {
        ReplicaFile? current;
        lock (gate) current = file;
        if (current is null || !current.TryEnter()) return false;
        bool holds;
        try
        {
            holds = current.Read(db => ReplicaShipped.Tables.Where(t => !Retired.Contains(t.Key)).All(t =>
                t.Value.IsSubsetOf(db.Rows("SELECT name FROM pragma_table_info(?1, 'main')", r => r.GetString(0), t.Key))));
        }
        catch (SqliteException)
        {
            holds = false;
        }
        finally
        {
            current.Exit();
        }
        if (holds) return false;
        Drop(current);
        return true;
    }

    /// <summary>
    /// Makes the snapshot at file current once it passes its check and its own objects and search
    /// index are built inside it; the file is taken either way. A snapshot that fails leaves the
    /// current replica as it was. Reads the snapshot whole, so not on the UI's thread.
    /// </summary>
    public void Adopt(string file)
    {
        try
        {
            long version;
            using (var db = Sql.Connect(file, readOnly: true))
            {
                if (!Sound(db)) throw new ReplicaException(ReplicaFailure.Damaged);
                version = Check(db);
            }
            using (var db = Sql.Connect(file))
            {
                ReplicaPeople.Register(db, () => Viewer);
                db.Execute("BEGIN IMMEDIATE");
                db.Execute($"CREATE TABLE sync_state (version INTEGER NOT NULL, cursor TEXT, {ReplicaShown.SyncedAt})");
                db.Execute("INSERT INTO sync_state VALUES (?1, NULL, ?2)", version, time.GetUtcNow().ToUnixTimeMilliseconds());
                ReplicaShown.InstallOwn(db);
                ReplicaSearch.Build(db);
                db.Execute("COMMIT");
            }
            Directory.CreateDirectory(Folder);
            OpenQueue();
            // Unique, so a snapshot at the current version never lands on the open file.
            var adopted = $"replica-{version}-{Guid.NewGuid()}.sqlite";
            File.Move(file, Path.Combine(Folder, adopted));
            ReplicaFile? opened = null;
            try
            {
                opened = ReplicaFile.Open(Path.Combine(Folder, adopted), QueuePath, () => Viewer);
                // The rename and this write are the commit: a crash before it keeps the old replica.
                var pointing = Pointer + ".part";
                File.WriteAllText(pointing, adopted);
                File.Move(pointing, Pointer, overwrite: true);
            }
            catch
            {
                opened?.Retire();
                Remove(n => n.StartsWith(adopted, StringComparison.Ordinal));
                throw;
            }
            Install(opened, adopted);
            Emit(ReplicaChanges.Everything);
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Deleted at the next open, as any file left behind.
            }
        }
    }

    /// <summary>Off the caller's thread. A read that meets a swap runs on the new replica, so none sees a closed one.</summary>
    public async Task<T> ReadAsync<T>(Func<SqliteConnection, T> body)
    {
        while (true)
        {
            var current = Current();
            if (!current.TryEnter()) continue;
            try
            {
                return await Task.Run(() => current.Read(body)).ConfigureAwait(false);
            }
            finally
            {
                current.Exit();
            }
        }
    }

    /// <summary>
    /// When the replica last caught up with the server, kept with it: null when nothing has synced,
    /// with no replica or one to be replaced, which a person reads as "Never"; no
    /// <see cref="LastSync.At"/> in a replica kept from before its time was, read as "Unknown".
    /// </summary>
    public async Task<LastSync?> LastSyncAsync()
    {
        try
        {
            return await ReadAsync(db => db.Rows("SELECT synced_at FROM sync_state",
                r => new LastSync(r.IsDBNull(0) ? null : DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(0)))).FirstOrDefault()).ConfigureAwait(false);
        }
        catch (ReplicaException e) when (e.Failure == ReplicaFailure.Empty)
        {
            return null;
        }
    }

    /// <summary>
    /// The one writer, for applying the server's changes and this device's actions alike, in one
    /// transaction off the caller's thread. body answers with what it changed, which the followers
    /// hear once the write commits.
    /// </summary>
    public async Task<T> WriteAsync<T>(Func<SqliteConnection, (T Value, ReplicaChanges Changes)> body)
    {
        while (true)
        {
            var current = Current();
            if (!current.TryEnter()) continue;
            try
            {
                var (value, changes) = await current.WriteAsync(body).ConfigureAwait(false);
                Emit(changes);
                return value;
            }
            finally
            {
                current.Exit();
            }
        }
    }

    /// <summary>
    /// Calls handle with each change committed from now on, as the viewer hears it, on the context
    /// this is called on, until the returned handle is disposed. Every group changes whole on a new
    /// replica, on a replica whose people moved at open and on a change of viewer.
    /// </summary>
    public IDisposable OnChange(Action<ReplicaChange> handle)
    {
        var follower = new Follower(this, handle, SynchronizationContext.Current);
        lock (followers) followers.Add(follower);
        return follower;
    }

    /// <summary>
    /// item plays on this device at positionMs, or nothing does (null, as while paused): the echoes
    /// of its own reports are held from the followers as <see cref="PlaybackEcho"/> says, and those
    /// held come back as one change when another item or nothing plays.
    /// </summary>
    public void PlayingHere(Guid? item, long positionMs = 0)
    {
        if (echo.Play(item, positionMs) is { } held) Tell([held]);
    }

    /// <summary>Signed out, or on another server: the replica and the unsent actions go.</summary>
    public void Wipe()
    {
        Close();
        // After every value kept before it: one written later could land in the next session's files.
        Task pending;
        lock (KeepGate) pending = keeping;
        pending.Wait();
        if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
    }

    /// <summary>Lets go of the files, keeping them, for another replica to open; this one reads as empty.</summary>
    public void Close() => Install(null, null);

    public void Dispose() => Close();

    /// <summary>
    /// Closes and deletes the replica when SQLite's check finds it damaged, keeping the queue, so
    /// the store is empty until a snapshot; true when it did. The check reads the whole file, so a
    /// session runs it once in the background rather than <see cref="Open"/> on the way in.
    /// </summary>
    public async Task<bool> DropDamagedAsync()
    {
        ReplicaFile? current;
        lock (gate) current = file;
        if (current is null || !current.TryEnter()) return false;
        bool damaged;
        try
        {
            damaged = !await Task.Run(() => current.Read(Sound)).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            damaged = IsCorrupt(e);
        }
        finally
        {
            current.Exit();
        }
        // A snapshot adopted meanwhile was checked whole.
        return damaged && Drop(current);
    }

    private ReplicaFile Current()
    {
        lock (gate) return file ?? throw new ReplicaException(ReplicaFailure.Empty);
    }

    /// <summary>Makes opened current and retires the file it replaces, whose files go once it closes.</summary>
    private void Install(ReplicaFile? opened, string? openedName)
    {
        ReplicaFile? old;
        string? oldName;
        lock (gate)
        {
            (old, oldName) = (file, name);
            (file, name) = (opened, openedName);
        }
        if (old is null) return;
        // Kept files stay, as on a close; a replaced one goes.
        old.Retire(oldName is not null && oldName != openedName && openedName is not null ? () => Remove(n => n.StartsWith(oldName, StringComparison.Ordinal)) : null);
    }

    /// <summary>Takes dropped out while it is still current, deleting it and `current`; false when it was replaced meanwhile.</summary>
    private bool Drop(ReplicaFile dropped)
    {
        string? droppedName;
        lock (gate)
        {
            if (file != dropped) return false;
            droppedName = name;
            (file, name) = (null, null);
        }
        File.Delete(Pointer);
        dropped.Retire(() => Remove(n => droppedName is not null && n.StartsWith(droppedName, StringComparison.Ordinal)));
        return true;
    }

    private void Emit(ReplicaChanges changes)
    {
        Tell([.. changes.PerGroup().Select(c => c.HeardBy(Viewer)).OfType<ReplicaChange>().Where(echo.Passes)]);
    }

    private void Tell(List<ReplicaChange> heard)
    {
        if (heard.Count == 0) return;
        Follower[] all;
        lock (followers) all = [.. followers];
        foreach (var follower in all) follower.Tell(heard);
    }

    /// <summary>moved says whether its people moved to their filtered views.</summary>
    private ReplicaFile Checked(string named, out bool moved)
    {
        if (named.Length == 0 || named != Path.GetFileName(named)) throw new ReplicaException(ReplicaFailure.Damaged);
        var path = Path.Combine(Folder, named);
        if (!File.Exists(path)) throw new ReplicaException(ReplicaFailure.Empty);
        var opened = ReplicaFile.Open(path, QueuePath, () => Viewer);
        try
        {
            opened.Read(Check);
            opened.Read(CheckApplied);
            // A replica adopted before its people were filtered moves them now.
            moved = opened.Write(ReplicaShown.InstallOwn);
        }
        catch
        {
            opened.Retire();
            throw;
        }
        return opened;
    }

    /// <summary>Creates the queue's tables where missing; throws when the file is damaged.</summary>
    private void OpenQueue()
    {
        using var db = Sql.Connect(QueuePath, create: true);
        db.Execute("PRAGMA journal_mode = WAL");
        db.Execute("BEGIN IMMEDIATE");
        try
        {
            if (db.Text("PRAGMA quick_check") != "ok") throw new ReplicaException(ReplicaFailure.Damaged);
            // A queue of integer profile ids holds actions no server replays: they go.
            var profile = db.Text("SELECT type FROM pragma_table_info('action') WHERE name = 'profile_id'");
            if (profile is not null && profile != "BLOB") db.Execute("DROP TABLE IF EXISTS action; DROP TABLE IF EXISTS action_touch");
            db.Execute(QueueSchema);
            db.Execute("COMMIT");
        }
        catch
        {
            db.Execute("ROLLBACK");
            throw;
        }
    }

    /// <summary>The replica's version, when it is in a schema this build reads.</summary>
    private static long Check(SqliteConnection db)
    {
        var meta = db.Rows(
            "SELECT schema, version FROM replica_meta WHERE typeof(schema) = 'integer' AND typeof(version) = 'integer' AND typeof(household_id) = 'blob'",
            r => (Schema: r.GetInt64(0), Version: r.GetInt64(1)));
        if (meta.Count == 0) throw new ReplicaException(ReplicaFailure.Damaged);
        var (schema, version) = meta[0];
        if (schema is < SchemaMin or > SchemaMax) throw new ReplicaException(ReplicaFailure.Unsupported, schema);
        return version;
    }

    /// <summary>Seqs are never reused, so a replica that applied one past the last the queue issued holds a change the queue lost.</summary>
    private static bool CheckApplied(SqliteConnection db)
    {
        if (!ReplicaShown.Holds(db, AppliedTable, "table")) return true;
        var applied = db.Long($"SELECT max(seq) FROM main.{AppliedTable}") ?? 0;
        var issued = db.Long("SELECT seq FROM queue.sqlite_sequence WHERE name = 'action'") ?? 0;
        return applied <= issued ? true : throw new ReplicaException(ReplicaFailure.Damaged);
    }

    private static bool Sound(SqliteConnection db) => db.Text("PRAGMA main.quick_check") == "ok";

    private static bool IsCorrupt(Exception e) =>
        e is ReplicaException { Failure: ReplicaFailure.Damaged } or SqliteException { SqliteErrorCode: 11 or 26 };

    private void Remove(Func<string, bool> doomed)
    {
        if (!Directory.Exists(Folder)) return;
        foreach (var path in Directory.EnumerateFiles(Folder))
        {
            if (!doomed(Path.GetFileName(path))) continue;
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // Still open elsewhere; the next open deletes it.
            }
        }
    }

    private sealed class Follower(Replica replica, Action<ReplicaChange> handle, SynchronizationContext? context) : IDisposable
    {
        private bool disposed;

        public void Tell(List<ReplicaChange> changes)
        {
            if (context is null) Deliver(changes);
            else context.Post(_ => Deliver(changes), null);
        }

        public void Dispose()
        {
            disposed = true;
            lock (replica.followers) replica.followers.Remove(this);
        }

        private void Deliver(List<ReplicaChange> changes)
        {
            foreach (var change in changes)
                if (!disposed) handle(change);
        }
    }
}
