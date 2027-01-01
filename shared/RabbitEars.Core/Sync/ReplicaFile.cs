using Microsoft.Data.Sqlite;

namespace RabbitEars.Core.Sync;

/// <summary>
/// The connections to one replica file, each with the queue attached: one writer, taken in turn,
/// and a few readers, which WAL lets read beside it. Retired, it closes once the reads and the
/// write in flight on it end.
/// </summary>
internal sealed class ReplicaFile
{
    private const int Readers = 4;

    private readonly string path;
    private readonly string queue;
    private readonly Func<Guid?> viewer;
    private readonly SemaphoreSlim writing = new(1, 1);
    private readonly Stack<SqliteConnection> idle = [];
    private readonly SqliteConnection writer;
    private int users;
    private bool retired;
    private Action? closed;

    private ReplicaFile(string path, string queue, Func<Guid?> viewer)
    {
        this.path = path;
        this.queue = queue;
        this.viewer = viewer;
        writer = Connect(readOnly: false);
        try
        {
            writer.Execute("PRAGMA journal_mode = WAL");
        }
        catch
        {
            writer.Dispose();
            throw;
        }
    }

    public string Path => path;

    public static ReplicaFile Open(string path, string queue, Func<Guid?> viewer) => new(path, queue, viewer);

    /// <summary>False once retired: the caller reads the replica that replaced it.</summary>
    public bool TryEnter()
    {
        lock (idle)
        {
            if (retired) return false;
            users++;
            return true;
        }
    }

    public void Exit()
    {
        lock (idle)
        {
            users--;
            if (!retired || users > 0) return;
        }
        Close();
    }

    /// <summary>Closes the file once nothing uses it, then runs then, as to delete it.</summary>
    public void Retire(Action? then = null)
    {
        lock (idle)
        {
            retired = true;
            closed = then;
            if (users > 0) return;
        }
        Close();
    }

    public T Read<T>(Func<SqliteConnection, T> body)
    {
        SqliteConnection? db;
        lock (idle) idle.TryPop(out db);
        db ??= Connect(readOnly: true);
        try
        {
            return body(db);
        }
        finally
        {
            lock (idle)
            {
                if (idle.Count < Readers) idle.Push(db);
                else db.Dispose();
            }
        }
    }

    /// <summary>body in one transaction on the writer, rolled back when it throws.</summary>
    public T Write<T>(Func<SqliteConnection, T> body)
    {
        writing.Wait();
        try
        {
            return Transaction(body);
        }
        finally
        {
            writing.Release();
        }
    }

    /// <summary>As <see cref="Write{T}"/>, off the caller's thread, waiting its turn without holding one.</summary>
    public async Task<T> WriteAsync<T>(Func<SqliteConnection, T> body)
    {
        await writing.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Transaction(body)).ConfigureAwait(false);
        }
        finally
        {
            writing.Release();
        }
    }

    private T Transaction<T>(Func<SqliteConnection, T> body)
    {
        writer.Execute("BEGIN IMMEDIATE");
        try
        {
            var value = body(writer);
            writer.Execute("COMMIT");
            return value;
        }
        catch
        {
            writer.Execute("ROLLBACK");
            throw;
        }
    }

    private SqliteConnection Connect(bool readOnly)
    {
        var db = Sql.Connect(path);
        try
        {
            ReplicaPeople.Register(db, viewer);
            db.Execute("ATTACH DATABASE ?1 AS queue", queue);
            // Without a limit each log stays at the largest size a sync ever grew it to.
            db.Execute($"PRAGMA main.journal_size_limit = {Replica.WalSizeLimit}; PRAGMA queue.journal_size_limit = {Replica.WalSizeLimit}");
            if (readOnly) db.Execute("PRAGMA query_only = ON");
        }
        catch
        {
            db.Dispose();
            throw;
        }
        return db;
    }

    private void Close()
    {
        writer.Dispose();
        lock (idle)
            while (idle.TryPop(out var db)) db.Dispose();
        closed?.Invoke();
    }
}
