using System.Text.Json;
using Microsoft.Kiota.Abstractions;
using RabbitEars.Api.Models;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

public class ActionQueueTests
{
    private static ActionQueue Queue(Replica replica, FakeServer server, List<(string, string?)>? told = null, Action? afterFlush = null, TimeProvider? time = null) =>
        new(replica, server.Connect(), (operation, code) => told?.Add((operation, code)), afterFlush, () => Task.Delay(Timeout.Infinite), time);

    /// <summary>A server that answers each batch by answer, given the ids of its actions.</summary>
    private static FakeServer Replaying(Func<List<Guid>, HttpResponseMessage> answer) =>
        new FakeServer().On("POST", "/sync/actions", sent => answer([.. sent.Json.GetProperty("actions").EnumerateArray().Select(a => a.GetProperty("id").GetGuid())]));

    private static HttpResponseMessage Results(IEnumerable<Guid> ids, string result = "accepted", string? code = null) =>
        FakeServer.Answer(200, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["results"] = ids.Select(id => new Dictionary<string, object?> { ["id"] = id, ["result"] = result, ["code"] = code }).ToList(),
        }));

    private static async Task QueueThree(ActionQueue queue)
    {
        foreach (var item in new[] { Watched, Started, Guid.CreateVersion7() }) await queue.PutWatchStateAsync(true, item, Admin);
    }

    [Fact]
    public async Task AnActWritesTheReplicaAndQueuesItsRequestTogether()
    {
        using var scratch = new Scratch();
        // After every change the recorded snapshot holds.
        var time = new ManualTime(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var heard = Heard(replica);

        await Queue(replica, new FakeServer(), time: time).PutWatchStateAsync(true, Started, Admin);

        var ms = time.GetUtcNow().ToUnixTimeMilliseconds();
        Assert.Equal((1L, 1L, ms), await replica.ReadAsync(db => db.Rows(
            "SELECT watched, play_count, changed_at FROM watch_state WHERE account_id = ?1 AND item_id = ?2",
            r => (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)), Admin, Started).Single()));
        var (operation, method, path, body) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("putWatchState", "PUT", $"/profiles/{Admin}/watch-state/{Started}"), (operation, method, path));
        using var json = JsonDocument.Parse(body!);
        Assert.True(json.RootElement.GetProperty("watched").GetBoolean());
        Assert.Equal(time.GetUtcNow(), json.RootElement.GetProperty("at").GetDateTimeOffset());
        var change = Assert.Single(heard);
        Assert.Equal(ReplicaGroup.Watched, change.Group);
        Assert.True(change.Names("watch_state", new RowKey(Admin, Started)));
    }

    [Fact]
    public async Task AnActWhoseWriteFailsQueuesNothing()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var queue = Queue(replica, new FakeServer());
        var heard = Heard(replica);

        await Assert.ThrowsAnyAsync<Exception>(() => queue.ActAsync(Admin, "putWatchState",
            at => queue.Api.Profiles[Admin].WatchState[Started].ToPutRequestInformation(new WatchStateInput { Watched = true, At = at }),
            [ActionQueue.Touch("watch_state", Admin, Started)],
            (db, _) =>
            {
                db.Execute($"UPDATE {ReplicaPeople.Stored("watch_state")} SET watched = 1");
                throw new InvalidOperationException("apply failed");
            }));

        Assert.Empty(Queued(scratch.Folder));
        Assert.Empty(heard);
        Assert.Equal(1, await replica.ReadAsync(db => db.Long($"SELECT count(*) FROM {ReplicaPeople.Stored("watch_state")} WHERE watched = 1")));
    }

    [Fact]
    public async Task AFlushSendsTheQueueInOrderAndKeepsWhatAFailureLeftUnanswered()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var batches = new List<List<Guid>>();
        var server = Replaying(ids =>
        {
            batches.Add(ids);
            // The first batch stops at a server failure on its second action.
            return Results(batches.Count == 1 ? ids.Take(1) : ids);
        });
        var flushed = 0;
        var queue = Queue(replica, server, afterFlush: () => flushed++);
        await QueueThree(queue);

        Assert.Equal(FlushResult.Offline, await queue.FlushAsync());
        Assert.Equal(2, Queued(scratch.Folder).Count);
        Assert.Equal(FlushResult.Done, await queue.FlushAsync());

        Assert.Empty(Queued(scratch.Folder));
        Assert.Equal([3, 2], batches.Select(b => b.Count));
        Assert.Equal(batches[0][1..], batches[1]);
        Assert.Equal(2, flushed);
        var sent = server.Sent("POST", "/sync/actions")[0].Json;
        Assert.Equal(ActionQueue.ReplayVersion, sent.GetProperty("apiVersion").GetString());
        var first = sent.GetProperty("actions")[0];
        Assert.Equal(Admin, first.GetProperty("actingProfileId").GetGuid());
        Assert.Equal($"/profiles/{Admin}/watch-state/{Watched}", first.GetProperty("path").GetString());
        Assert.Equal("watch_state", first.GetProperty("touched")[0].GetProperty("table").GetString());
        Assert.Equal([Admin.ToString(), Watched.ToString()], first.GetProperty("touched")[0].GetProperty("key").EnumerateArray().Select(k => k.GetString()));
    }

    [Theory]
    [InlineData(400)]
    [InlineData(413)]
    public async Task ABatchRefusedWholeGoesOneByOneAndTheActionRefusedAloneIsDropped(int status)
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var told = new List<(string, string?)>();
        var batches = new List<List<Guid>>();
        Guid? refused = null;
        var server = Replaying(ids =>
        {
            batches.Add(ids);
            if (ids.Count > 1) return FakeServer.Refusal(status, "invalid");
            refused ??= batches.Count == 3 ? ids[0] : null;
            return ids[0] == refused ? FakeServer.Refusal(status, "invalid") : Results(ids);
        });
        var queue = Queue(replica, server, told);
        await QueueThree(queue);

        Assert.Equal(FlushResult.Done, await queue.FlushAsync());

        Assert.Empty(Queued(scratch.Folder));
        Assert.Equal([3, 1, 1, 1], batches.Select(b => b.Count));
        Assert.Equal([("putWatchState", (string?)"invalid")], told);
    }

    [Fact]
    public async Task ARejectionIsToldUnlessItIsTheConflictOfACreateTheServerMade()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var told = new List<(string, string?)>();
        var queue = Queue(replica, Replaying(ids => Results(ids, "rejected", "conflict")), told);
        await replica.WriteAsync(db => (db.Execute(
            "INSERT INTO queue.action(uuid, operation_id, method, path, body, profile_id, at) VALUES (?1, 'createPlaylist', 'POST', '/playlists', NULL, ?2, 0)",
            Guid.CreateVersion7().ToString(), Admin), ReplicaChanges.None));
        await queue.PutWatchStateAsync(true, Started, Admin);

        Assert.Equal(FlushResult.Done, await queue.FlushAsync());

        Assert.Equal([("putWatchState", (string?)"conflict")], told);
    }

    [Fact]
    public async Task AServerThatReplaysNoBatchFromThisBuildKeepsTheQueue()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var server = Replaying(ids => Results(ids, "rejected", "unsupported_version"));
        var queue = Queue(replica, server);
        await queue.PutWatchStateAsync(true, Started, Admin);

        Assert.Equal(FlushResult.Unsupported, await queue.FlushAsync());
        Assert.Equal(FlushResult.Unsupported, await queue.FlushAsync());

        Assert.Single(Queued(scratch.Folder));
        Assert.Single(server.Sent("POST", "/sync/actions"));
    }

    [Fact]
    public async Task AServerThatRefusesTheDeviceEndsTheFlush()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var queue = Queue(replica, Replaying(_ => FakeServer.Refusal(401, "unauthorized")));
        await queue.PutWatchStateAsync(true, Started, Admin);

        Assert.Equal(FlushResult.Refused, await queue.FlushAsync());

        Assert.True(queue.Refusal!.SignedOut);
        Assert.Single(Queued(scratch.Folder));
    }

    [Fact]
    public async Task AnUnreachableServerLeavesTheQueueToTheNextFlush()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var queue = Queue(replica, new FakeServer().OnAsync("POST", "/sync/actions", _ => throw new HttpRequestException("unreachable")));
        await queue.PutWatchStateAsync(true, Started, Admin);

        Assert.Equal(FlushResult.Offline, await queue.FlushAsync());

        Assert.Single(Queued(scratch.Folder));
    }

    [Fact]
    public async Task AStoppedQueueSendsNothingMoreOnceTheBatchInFlightIsAnswered()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var answer = new TaskCompletionSource();
        var server = new FakeServer().OnAsync("POST", "/sync/actions", async sent =>
        {
            await answer.Task;
            return FakeServer.Accepted(sent);
        });
        var queue = Queue(replica, server);
        await queue.PutWatchStateAsync(true, Watched, Admin);
        var flushed = queue.FlushAsync();
        await Until(() => server.Sent("POST", "/sync/actions").Count == 1);
        await queue.PutWatchStateAsync(true, Started, Admin);
        // Asked during the drain, which would go on to send it.
        _ = queue.FlushAsync();

        var stopped = queue.StopAsync();
        answer.SetResult();
        await stopped;

        Assert.Equal(FlushResult.Offline, await flushed);
        Assert.Single(server.Sent("POST", "/sync/actions"));
        Assert.Equal($"/profiles/{Admin}/watch-state/{Started}", Assert.Single(Queued(scratch.Folder)).Path);
    }

    [Fact]
    public void ARequestIsRecordedRelativeToTheApiAndOnlyForAnOperationTheQueueSends()
    {
        var api = new FakeServer().Connect().Api;
        var put = api.Profiles[Admin].WatchState[Started].ToPutRequestInformation(new WatchStateInput { Watched = true });

        var (method, path, body) = ActionQueue.Record("putWatchState", put);

        Assert.Equal(("PUT", $"/profiles/{Admin}/watch-state/{Started}"), (method, path));
        Assert.True(JsonDocument.Parse(body!).RootElement.GetProperty("watched").GetBoolean());
        Assert.Throws<UnsendableActionException>(() => ActionQueue.Record("deleteItem", put));
        var get = api.Profiles[Admin].WatchState[Started].ToPutRequestInformation(new WatchStateInput { Watched = true });
        get.HttpMethod = Method.GET;
        Assert.Throws<UnsendableActionException>(() => ActionQueue.Record("putWatchState", get));
        Assert.Throws<UnsendableActionException>(() => ActionQueue.Record("putWatchState", new RequestInformation(Method.PUT, "{+baseurl}/profiles", new Dictionary<string, object> { ["baseurl"] = "https://media.example.com/api/v2" })));
    }
}
