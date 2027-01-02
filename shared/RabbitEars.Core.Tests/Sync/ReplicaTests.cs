using Microsoft.Data.Sqlite;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

public class ReplicaTests
{
    private static Task<long?> Count(Replica replica, string sql) => replica.ReadAsync(db => db.Long(sql));

    private static ActionQueue Queue(Replica replica, TimeProvider? time = null) =>
        new(replica, new FakeServer().Connect(), debounce: () => Task.Delay(Timeout.Infinite), time: time);

    /// <summary>Runs sql on the closed replica file current names, as another program would.</summary>
    private static void Alter(string folder, string sql)
    {
        var name = File.ReadAllText(Path.Combine(folder, "current")).Trim();
        using var db = Sql.Connect(Path.Combine(folder, name));
        ReplicaPeople.Register(db, () => null);
        db.Execute(sql);
    }

    [Theory]
    [InlineData("current")]
    [InlineData("future")]
    public async Task ARecordedSnapshotIsAdoptedAndReopensAfterARestart(string set)
    {
        using var scratch = new Scratch();
        using (var replica = Adopted(scratch.Folder, set))
        {
            replica.Viewer = Admin;
            Assert.Equal(43, await Count(replica, "SELECT version FROM sync_state"));
            Assert.Equal(2, await Count(replica, "SELECT count(*) FROM watch_state"));
        }
        using var reopened = new Replica(scratch.Folder) { Viewer = Admin };
        reopened.Open();
        Assert.False(reopened.DropOutdated());
        Assert.Null(reopened.Unopened);
        Assert.Equal(2, await Count(reopened, "SELECT count(*) FROM watch_state"));
        Assert.Single(Directory.GetFiles(scratch.Folder, "replica-*.sqlite"));
    }

    [Fact]
    public async Task APeopleViewHidesAnAccountTheViewerIsNotPairedWith()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var stranger = Guid.Parse("01a2cbfa-6228-7688-92f6-52fc09e10499");
        var account = ReplicaPeople.Stored("account");
        await replica.WriteAsync(db =>
        {
            db.Execute($"CREATE TEMP TABLE copied AS SELECT * FROM {account} WHERE id = ?1", Kid);
            db.Execute("UPDATE copied SET id = ?1, household_id = ?1, name = 'Stranger'", stranger);
            db.Execute($"INSERT INTO {account} SELECT * FROM copied");
            return (0, ReplicaChanges.None);
        });
        replica.Viewer = Admin;
        Task<List<string>> Names() => replica.ReadAsync(db => db.Rows("SELECT name FROM account ORDER BY name", r => r.GetString(0)));
        Assert.Equal(["Kit", "admin@example.test"], await Names());

        await replica.WriteAsync(db => (db.Execute($"INSERT INTO {ReplicaPeople.Stored("account_visible")} VALUES (?1, ?2)", Admin, stranger), ReplicaChanges.None));
        Assert.Equal(["Kit", "Stranger", "admin@example.test"], await Names());
    }

    [Fact]
    public async Task AReplicaThatFailsToOpenIsDeletedAndTheQueueKept()
    {
        using var scratch = new Scratch();
        using (var replica = Adopted(scratch.Folder))
            await Queue(replica).PutWatchStateAsync(true, Started, Admin);
        var name = File.ReadAllText(Path.Combine(scratch.Folder, "current")).Trim();
        await File.WriteAllBytesAsync(Path.Combine(scratch.Folder, name), new byte[8192], TestContext.Current.CancellationToken);

        using var reopened = new Replica(scratch.Folder);
        reopened.Open();
        Assert.True(reopened.IsEmpty);
        Assert.NotNull(reopened.Unopened);
        Assert.False(File.Exists(Path.Combine(scratch.Folder, name)));
        Assert.Equal("putWatchState", Assert.Single(Queued(scratch.Folder)).Operation);
    }

    [Fact]
    public async Task AReplicaSQLiteFindsDamagedIsDroppedInTheBackgroundAndTheQueueKept()
    {
        using var scratch = new Scratch();
        using (var replica = Adopted(scratch.Folder))
            await Queue(replica).PutWatchStateAsync(true, Started, Admin);
        var path = Path.Combine(scratch.Folder, File.ReadAllText(Path.Combine(scratch.Folder, "current")).Trim());
        long page, root;
        using (var db = Sql.Connect(path, readOnly: true))
        {
            page = db.Long("PRAGMA page_size")!.Value;
            root = db.Long("SELECT rootpage FROM sqlite_schema WHERE name = 'chapter'")!.Value;
        }
        await using (var file = File.OpenWrite(path))
        {
            file.Position = (root - 1) * page;
            await file.WriteAsync(Enumerable.Repeat((byte)0xff, (int)page).ToArray(), TestContext.Current.CancellationToken);
        }

        using var reopened = new Replica(scratch.Folder);
        reopened.Open();
        Assert.False(reopened.IsEmpty);
        Assert.True(await reopened.DropDamagedAsync());
        Assert.True(reopened.IsEmpty);
        Assert.False(File.Exists(Path.Combine(scratch.Folder, "current")));
        await Until(() => !File.Exists(path));
        Assert.Single(Queued(scratch.Folder));
    }

    [Fact]
    public async Task AReplicaLackingWhatTheServerShipsIsDroppedAtLaunchAndTheQueueKept()
    {
        using var scratch = new Scratch();
        using (var replica = Adopted(scratch.Folder))
            await Queue(replica).PutWatchStateAsync(true, Started, Admin);
        Alter(scratch.Folder, "ALTER TABLE chapter DROP COLUMN title");

        using var reopened = new Replica(scratch.Folder);
        reopened.Open();
        Assert.True(reopened.DropOutdated());
        Assert.True(reopened.IsEmpty);
        Assert.Single(Queued(scratch.Folder));
        reopened.Close();
        reopened.Open();
        Assert.True(reopened.IsEmpty);
    }

    [Fact]
    public async Task ASnapshotBeforeRunsHoldsAnEmptyRunTableAndASubtitleModeNobodySet()
    {
        using var scratch = new Scratch();
        Adopted(scratch.Folder, "0.60.0").Dispose();

        using var reopened = new Replica(scratch.Folder);
        reopened.Open();
        Assert.False(reopened.DropOutdated());
        Assert.Equal(0, await Count(reopened, "SELECT count(*) FROM show_progress"));
        Assert.Equal(0, await Count(reopened, "SELECT count(subtitle_mode) FROM account"));
    }

    [Theory]
    [InlineData("DROP VIEW shown_credit")]
    [InlineData("DROP VIEW shown_credit; CREATE TABLE shown_credit (credit_id BLOB, PRIMARY KEY (credit_id))")]
    [InlineData("DROP VIEW shown_credit; CREATE VIEW shown_credit AS SELECT id AS credit_id FROM credit")]
    public void ARetiredTableMayBeAViewOrMissing(string sql)
    {
        using var scratch = new Scratch();
        Adopted(scratch.Folder).Close();
        Alter(scratch.Folder, sql);

        using var reopened = new Replica(scratch.Folder);
        reopened.Open();
        Assert.False(reopened.DropOutdated());
        Assert.False(reopened.IsEmpty);
    }

    [Fact]
    public async Task ASnapshotInASchemaThisBuildDoesNotReadLeavesTheReplicaAsItWas()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var part = Download(replica);
        using (var db = Sql.Connect(part)) db.Execute("UPDATE replica_meta SET schema = 2");

        var refused = Assert.Throws<ReplicaException>(() => replica.Adopt(part));
        Assert.Equal(ReplicaFailure.Unsupported, refused.Failure);
        Assert.Equal(2, refused.Schema);
        Assert.False(File.Exists(part));
        Assert.Equal(43, await Count(replica, "SELECT version FROM sync_state"));
    }

    [Fact]
    public async Task AChangeWhoseActionTheQueueLostFailsTheReplicaAtOpen()
    {
        using var scratch = new Scratch();
        using (var replica = Adopted(scratch.Folder))
            await Queue(replica).PutWatchStateAsync(true, Started, Admin);
        // As a crash after the replica's commit and before the queue's.
        using (var queue = Sql.Connect(Path.Combine(scratch.Folder, Replica.QueueName)))
            queue.Execute("DELETE FROM action; DELETE FROM action_touch; DELETE FROM sqlite_sequence");

        using var reopened = new Replica(scratch.Folder);
        reopened.Open();
        Assert.True(reopened.IsEmpty);
        Assert.Contains("damaged", reopened.Unopened);
    }

    [Fact]
    public async Task AnActionTheReplicaLostIsKeptToSend()
    {
        using var scratch = new Scratch();
        using (var replica = Adopted(scratch.Folder))
            await Queue(replica).PutWatchStateAsync(true, Started, Admin);
        Alter(scratch.Folder, $"DROP TABLE {Replica.AppliedTable}");

        using var reopened = new Replica(scratch.Folder);
        reopened.Open();
        Assert.False(reopened.IsEmpty);
        Assert.Single(Queued(scratch.Folder));
    }

    [Fact]
    public async Task EveryConnectionBoundsBothWriteAheadLogs()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        static (string?, string?, long?, long?) Journal(SqliteConnection db) =>
            (db.Text("PRAGMA main.journal_mode"), db.Text("PRAGMA queue.journal_mode"),
                db.Long("PRAGMA main.journal_size_limit"), db.Long("PRAGMA queue.journal_size_limit"));
        var bounded = ("wal", "wal", (long?)Replica.WalSizeLimit, (long?)Replica.WalSizeLimit);

        Assert.Equal(bounded, await replica.ReadAsync(Journal));
        Assert.Equal(bounded, await replica.WriteAsync(db => (Journal(db), ReplicaChanges.None)));
    }

    [Fact]
    public async Task TheLastSyncIsKeptWithTheReplica()
    {
        using var scratch = new Scratch();
        var time = new ManualTime();
        using (var empty = new Replica(scratch.Folder))
        {
            empty.Open();
            Assert.Null(await empty.LastSyncAsync());
        }
        using (var replica = Adopted(scratch.Folder, time: time))
            Assert.Equal(time.GetUtcNow(), (await replica.LastSyncAsync())!.At);
        using (var reopened = new Replica(scratch.Folder))
        {
            reopened.Open();
            Assert.Equal(time.GetUtcNow(), (await reopened.LastSyncAsync())!.At);
        }
        Alter(scratch.Folder, "ALTER TABLE sync_state DROP COLUMN synced_at");

        using var kept = new Replica(scratch.Folder);
        kept.Open();
        Assert.Equal(new LastSync(null), await kept.LastSyncAsync());
    }

    [Theory]
    [InlineData("local", "preferred", 1)]
    [InlineData("remote", "only", 1)]
    [InlineData("local", "only", 0)]
    [InlineData(null, null, 0)]
    public async Task CreditsShowWhileTheServerShowsRemoteMetadata(string? source, string? mode, long shown)
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        await replica.WriteAsync(db =>
        {
            db.Execute("INSERT INTO credit (id, item_id, person_id, kind, position) VALUES (?1, ?2, ?1, 'cast', 0)", Guid.CreateVersion7(), Watched);
            db.Execute("UPDATE server_info SET metadata_source = ?1, metadata_mode = ?2", source, mode);
            return (0, ReplicaChanges.None);
        });
        Assert.Equal(shown, await Count(replica, $"SELECT count(*) FROM {ReplicaShown.ShownCredits} c"));
    }
}
