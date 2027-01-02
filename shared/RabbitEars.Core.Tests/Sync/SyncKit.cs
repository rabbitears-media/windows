using System.Collections.Concurrent;
using System.Web;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>A replica folder of the test's own, deleted after it.</summary>
public sealed class Scratch : IDisposable
{
    private static readonly string Run = Path.Combine(Path.GetTempPath(), $"rabbitears-run-{Environment.ProcessId}");

    static Scratch() => AppDomain.CurrentDomain.ProcessExit += (_, _) =>
    {
        try
        {
            Directory.Delete(Run, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left in the temporary folder, which the system empties.
        }
    };

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), $"rabbitears-replica-{Guid.NewGuid()}");

    /// <summary>A replica folder for a session no test ends; every one goes as the test run ends.</summary>
    public static string Lasting() => Path.Combine(Run, Guid.NewGuid().ToString());

    public void Dispose()
    {
        if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
    }
}

/// <summary>The recorded snapshots and sync answers, and replicas made from them.</summary>
internal static class SyncKit
{
    /// <summary>The current set's household: an adult and a kid, each seeing the other.</summary>
    public static readonly Guid Admin = Guid.Parse("01a2d45c-70be-7269-8fa1-7139b049beed");

    public static readonly Guid Kid = Guid.Parse("01a2d45c-710f-7219-82ed-5c359d9f8cca");

    /// <summary>An item the admin watched, and one the admin started.</summary>
    public static readonly Guid Watched = Guid.Parse("01a2d45c-710a-7b53-9bb1-1bc5d8b4816d");

    public static readonly Guid Started = Guid.Parse("01a2d45c-7105-70d4-9cd6-001ab393370e");

    public const string Ranges = """{"apiMax":"0.65.0","apiMin":"0.21.0","schemaMax":1,"schemaMin":1}""";

    public static string Snapshot(string set) => Path.Combine(AppContext.BaseDirectory, "Contract", set, "snapshot.sqlite");

    /// <summary>The set's snapshot as downloaded into the replica's folder.</summary>
    public static string Download(Replica replica, string set = "current")
    {
        Directory.CreateDirectory(replica.Folder);
        var part = replica.PartFile();
        File.Copy(Snapshot(set), part);
        return part;
    }

    public static Replica Adopted(string folder, string set = "current", TimeProvider? time = null)
    {
        var replica = new Replica(folder, time);
        replica.Open();
        replica.Adopt(Download(replica, set));
        return replica;
    }

    private static readonly ConcurrentDictionary<string, Lazy<string>> Seeds = new();

    /// <summary>A new folder holding, closed, a replica of the set's snapshot, copied from one adopted once a run.</summary>
    public static string Seeded(string set = "current")
    {
        var seed = Seeds.GetOrAdd(set, s => new Lazy<string>(() =>
        {
            var folder = Scratch.Lasting();
            Adopted(folder, s).Dispose();
            return folder;
        })).Value;
        var copy = Scratch.Lasting();
        Directory.CreateDirectory(copy);
        foreach (var file in Directory.EnumerateFiles(seed)) File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
        return copy;
    }

    /// <summary>The set's recorded server, which answers getSyncSnapshot and getSyncChanges as <see cref="Contract.Server"/> does.</summary>
    public static FakeServer Recorded(string set = "current") => Contract.Server(set);

    /// <summary>A diff page; one with a cursor reports the version asked after, as the server does.</summary>
    public static string Page(long version, string? cursor = null, string tables = "[]", string tombstones = "[]") =>
        $$"""{"mode":"diff","ranges":{{Ranges}},"version":{{version}}{{(cursor is null ? "" : $",\"cursor\":\"{cursor}\"")}},"tables":{{tables}},"tombstones":{{tombstones}}}""";

    public static string? Query(Sent sent, string name) => HttpUtility.ParseQueryString(sent.Query)[name];

    /// <summary>What the replica's followers hear, as they hear it off any UI thread.</summary>
    public static ConcurrentQueue<ReplicaChange> Heard(Replica replica)
    {
        var heard = new ConcurrentQueue<ReplicaChange>();
        Task.Run(() => replica.OnChange(heard.Enqueue)).Wait();
        return heard;
    }

    /// <summary>The queue's actions as stored, read from its file.</summary>
    public static List<(string Operation, string Method, string Path, string? Body)> Queued(string folder)
    {
        using var db = Sql.Connect(Path.Combine(folder, Replica.QueueName));
        return db.Rows("SELECT operation_id, method, path, body FROM action ORDER BY seq",
            r => (r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : System.Text.Encoding.UTF8.GetString((byte[])r.GetValue(3))));
    }

    public static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }
}
