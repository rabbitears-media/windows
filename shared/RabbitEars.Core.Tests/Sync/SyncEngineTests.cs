using System.Text.Json;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

public class SyncEngineTests
{
    private static SyncEngine Engine(Replica replica, FakeServer server, Func<Task>? flush = null, Func<Task>? signOut = null) =>
        new(replica, server.Connect().Api, flush ?? (() => Task.CompletedTask), signOut ?? (() => Task.CompletedTask));

    private static Task<(long Position, long Watched)?> WatchState(Replica replica, Guid account, Guid item) =>
        replica.ReadAsync(db => db.Rows($"SELECT position_ms, watched FROM {ReplicaPeople.Stored("watch_state")} WHERE account_id = ?1 AND item_id = ?2",
            r => ((long, long)?)(r.GetInt64(0), r.GetInt64(1)), account, item).FirstOrDefault());

    public static TheoryData<string> Sets => [.. Contract.Sets];

    [Theory]
    [MemberData(nameof(Sets))]
    public async Task AnEmptyReplicaTakesTheRecordedSnapshotThenItsDiffThroughTheClient(string set)
    {
        using var scratch = new Scratch();
        using var replica = new Replica(scratch.Folder);
        replica.Open();
        var server = Recorded(set);
        using var diff = JsonDocument.Parse(Contract.Read(set, "getSyncChanges-diff.json"));
        var row = diff.RootElement.GetProperty("tables")[0].GetProperty("rows")[0];
        var (account, item) = (Guid.Parse(row[0].GetString()!), Guid.Parse(row[1].GetString()!));
        replica.Viewer = account;
        var heard = Heard(replica);

        await Engine(replica, server).CatchUpAsync();

        Assert.Equal((row[2].GetInt64(), row[3].GetInt64()), await WatchState(replica, account, item));
        var snapshot = set == "0.60.0" ? 42 : 43;
        Assert.Equal(snapshot + 1, await replica.ReadAsync(db => db.Long("SELECT version FROM sync_state")));
        Assert.Equal([null, $"{snapshot}"], server.Sent("GET", "/sync/changes").Select(s => Query(s, "afterVersion")));
        Assert.Single(server.Sent("GET", "/sync/snapshot"));
        Assert.All(heard.Take(7), c => Assert.Null(c.Rows));
        var watched = Assert.Single(heard.Skip(7));
        Assert.Equal(ReplicaGroup.Watched, watched.Group);
        Assert.True(watched.Names("watch_state", new RowKey(account, item)));
        Assert.Equal(item, Assert.Single(watched.Ids!));
    }

    [Fact]
    public async Task ADiffWritesOnlyTheRowsThatDifferAndPassesOverWhatTheReplicaLacks()
    {
        using var scratch = new Scratch();
        var time = new ManualTime();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var held = await replica.ReadAsync(db => db.Rows(
            $"SELECT position_ms, watched, play_count, last_played_at, changed_at, edition_id FROM {ReplicaPeople.Stored("watch_state")} WHERE account_id = ?1 AND item_id = ?2",
            r => $"{r.GetInt64(0)},{r.GetInt64(1)},{r.GetInt64(2)},{(r.IsDBNull(3) ? "null" : r.GetInt64(3))},{r.GetInt64(4)},{(r.IsDBNull(5) ? "null" : $"\"{Sql.Id((byte[])r.GetValue(5))}\"")}",
            Admin, Watched).Single());
        var heard = Heard(replica);
        var unheld = Guid.CreateVersion7();
        var server = Recorded()
            .On("GET", "/sync/changes", sent => FakeServer.Answer(200, Query(sent, "after") is null
                ? Page(43, cursor: "c1", tables: $$"""
                    [{"name":"watch_state","columns":["account_id","item_id","position_ms","watched","play_count","last_played_at","changed_at","edition_id","future_column"],
                      "rows":[["{{Admin}}","{{Watched}}",{{held}},"x"]]},
                     {"name":"future_table","columns":["id"],"rows":[["{{unheld}}"]]},
                     {"name":"shown_credit","columns":["credit_id"],"rows":[["{{unheld}}"]]}]
                    """)
                : Page(44, tombstones: $$"""
                    [{"table":"watch_state","keys":[["{{Admin}}","{{Started}}"],["{{Admin}}","{{unheld}}"]]},{"table":"future_table","keys":[["{{unheld}}"]]}]
                    """)));
        var engine = new SyncEngine(replica, server.Connect().Api, () => Task.CompletedTask, () => Task.CompletedTask, time);

        await engine.CatchUpAsync();

        var change = Assert.Single(heard);
        Assert.Equal(ReplicaGroup.Watched, change.Group);
        Assert.Equal([new RowKey(Admin, Started)], change.Rows!["watch_state"]);
        Assert.NotNull(await WatchState(replica, Admin, Watched));
        Assert.Null(await WatchState(replica, Admin, Started));
        Assert.Equal(0, await replica.ReadAsync(db => db.Long("SELECT count(*) FROM shown_credit WHERE credit_id = ?1", unheld)));
        Assert.Equal([("43", null), ("43", "c1")], server.Sent("GET", "/sync/changes").Select(s => (Query(s, "afterVersion"), Query(s, "after"))));
        Assert.Equal(44, await replica.ReadAsync(db => db.Long("SELECT version FROM sync_state")));
        Assert.Equal(time.GetUtcNow(), (await replica.LastSyncAsync())!.At);
    }

    [Fact]
    public async Task ASnapshotAnswerReplacesTheReplica()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var before = Directory.GetFiles(scratch.Folder, "replica-*.sqlite").Single();
        var asked = 0;
        var server = Recorded().On("GET", "/sync/changes", _ =>
            FakeServer.Answer(200, Interlocked.Increment(ref asked) == 1 ? $$"""{"mode":"snapshot","ranges":{{Ranges}}}""" : Page(43)));
        var heard = Heard(replica);

        await Engine(replica, server).CatchUpAsync();

        Assert.Single(server.Sent("GET", "/sync/snapshot"));
        Assert.Equal(Enum.GetValues<ReplicaGroup>(), heard.Select(c => c.Group));
        Assert.All(heard, c => Assert.Null(c.Rows));
        await Until(() => !File.Exists(before));
        Assert.Single(Directory.GetFiles(scratch.Folder, "replica-*.sqlite"));
    }

    [Theory]
    [InlineData("""{"mode":"unsupported","ranges":{"apiMax":"0.70.0","apiMin":"0.21.0","schemaMax":3,"schemaMin":2}}""")]
    [InlineData("""{"mode":"diff","version":43,"ranges":{"apiMax":"0.70.0","apiMin":"0.21.0","schemaMax":3,"schemaMin":2}}""")]
    [InlineData("""{"mode":"diff","version":43,"ranges":{"apiMax":"0.70.0","apiMin":"0.61.0","schemaMax":1,"schemaMin":1}}""")]
    public async Task AServerThatDoesNotSyncWithThisBuildStopsTheEngine(string answer)
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var server = Recorded().Json("GET", "/sync/changes", answer);
        var engine = Engine(replica, server);

        await engine.FollowAsync(cancel: TestContext.Current.CancellationToken);

        Assert.True(engine.Unsupported);
        Assert.Single(server.Sent("GET", "/sync/changes"));
        Assert.Empty(server.Sent("GET", "/sync/version"));
        Assert.Equal(43, await replica.ReadAsync(db => db.Long("SELECT version FROM sync_state")));
    }

    [Fact]
    public async Task APageThatMeetsQueuedActionsIsDroppedAndThePassFlushesAgain()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var flushes = 0;
        var server = Recorded();
        var engine = Engine(replica, server, flush: () => replica.WriteAsync(db =>
        {
            // The first flush leaves an action made meanwhile; the second sends it.
            if (++flushes == 1)
                db.Execute("INSERT INTO queue.action(uuid, operation_id, method, path, profile_id, at) VALUES ('u', 'putWatchState', 'PUT', '/x', ?1, 0)", Admin);
            else
                db.Execute("DELETE FROM queue.action");
            return (0, ReplicaChanges.None);
        }));

        await engine.CatchUpAsync();

        Assert.Equal(2, flushes);
        Assert.Equal(2, server.Sent("GET", "/sync/changes").Count);
        Assert.Equal((900000, 0), await WatchState(replica, Admin, Started));
    }

    [Fact]
    public async Task TheFollowLoopCatchesUpAtEachRingAndSignsOutAServerThatForgotTheDevice()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var rings = 0;
        var server = Recorded().On("GET", "/sync/version", _ => Interlocked.Increment(ref rings) == 1
            ? FakeServer.Answer(200, """{"changed":true}""")
            : FakeServer.Refusal(401, "unauthorized"));
        var signedOut = false;
        var engine = Engine(replica, server, signOut: () =>
        {
            signedOut = true;
            return Task.CompletedTask;
        });

        await engine.FollowAsync(cancel: TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.True(signedOut);
        Assert.Equal(2, rings);
        Assert.Equal(["43", "44"], server.Sent("GET", "/sync/changes").Select(s => Query(s, "afterVersion")));
    }
}
