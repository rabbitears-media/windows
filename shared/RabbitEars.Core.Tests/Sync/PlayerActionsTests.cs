using System.Text.Json;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Playback;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>The player's queued writes: a local play's position and finished play, and the Up next card's Autoplay.</summary>
public class PlayerActionsTests
{
    private static readonly ManualTime Time = new(new DateTimeOffset(2027, 1, 3, 0, 0, 0, TimeSpan.Zero));

    private static readonly Guid Edition = Guid.Parse("01a2d45c-7107-7410-b693-9e60d4a6917d");

    private static ActionQueue Queue(Replica replica) =>
        new(replica, new FakeServer().Connect(), null, null, () => Task.Delay(Timeout.Infinite), Time);

    private static Task<(long Position, long Watched, long Plays, long Changed, Guid? Edition)> State(Replica replica, Guid item) =>
        replica.ReadAsync(db => db.Rows("SELECT position_ms, watched, play_count, changed_at, edition_id FROM watch_state WHERE account_id = ?1 AND item_id = ?2",
            r => (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.IsDBNull(4) ? (Guid?)null : Sql.Id((byte[])r.GetValue(4))), Admin, item).Single());

    [Fact]
    public async Task ALocalPositionIsKeptAtTheQueuesInstantAndOnlyTheLastUnsentIsSent()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var heard = Heard(replica);
        var queue = Queue(replica);
        var at = Time.GetUtcNow().ToUnixTimeMilliseconds();

        await queue.PutWatchStateAsync(false, 700_000, null, Started, Admin);
        await queue.PutWatchStateAsync(false, 710_000, null, Started, Admin);

        Assert.Equal((710_000L, 0L, 0L, at, (Guid?)Edition), await State(replica, Started));
        var (operation, method, path, body) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("putWatchState", "PUT", $"/profiles/{Admin}/watch-state/{Started}"), (operation, method, path));
        using var json = JsonDocument.Parse(body!);
        Assert.Equal(710_000, json.RootElement.GetProperty("positionMs").GetInt64());
        Assert.False(json.RootElement.GetProperty("watched").GetBoolean());
        Assert.Equal(Time.GetUtcNow(), json.RootElement.GetProperty("at").GetDateTimeOffset());
        Assert.True(heard.Last().Names("watch_state", new RowKey(Admin, Started)));

        // A state watched otherwise keeps the one before it; one of the same watched, a mark among them, goes.
        await queue.PutWatchStateAsync(true, Started, Admin);
        await queue.PutWatchStateAsync(true, 3_000, null, Started, Admin);
        await queue.PutWatchStateAsync(false, 720_000, null, Started, Admin);
        Assert.Equal([(710_000L, false), (0L, true), (720_000L, false)], Queued(scratch.Folder).Select(q =>
        {
            using var sent = JsonDocument.Parse(q.Body!);
            return (sent.RootElement.GetProperty("positionMs").GetInt64(), sent.RootElement.GetProperty("watched").GetBoolean());
        }));
    }

    [Fact]
    public async Task AFinishedPlayCountsAndMarksAStateThatChangedNoLater()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var queue = Queue(replica);
        var ended = Time.GetUtcNow().AddMinutes(-1);

        await queue.RecordPlayAsync(Started, null, ended, Admin);
        await queue.RecordPlayAsync(Next, Guid.CreateVersion7(), Time.GetUtcNow().AddMinutes(5), Admin);

        Assert.Equal((0L, 1L, 1L, ended.ToUnixTimeMilliseconds(), (Guid?)Edition), await State(replica, Started));
        // A time ahead of the queue's is taken as its.
        Assert.Equal(Time.GetUtcNow().ToUnixTimeMilliseconds(), (await State(replica, Next)).Changed);
        var (operation, method, path, body) = Queued(scratch.Folder)[0];
        Assert.Equal(("recordPlay", "POST", $"/profiles/{Admin}/watch-state/{Started}/plays"), (operation, method, path));
        using var json = JsonDocument.Parse(body!);
        Assert.Equal(ended, json.RootElement.GetProperty("at").GetDateTimeOffset());
    }

    [Fact]
    public async Task AutoplayIsSavedInTheProfilesRowAndQueued()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var heard = Heard(replica);

        await Queue(replica).SetAutoplayAsync(Admin, false, Admin);

        Assert.False((await replica.ReadAsync(db => PlayerRows.Settings(db, Admin))).Autoplay);
        var (operation, method, path, body) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("setProfilePreferences", "PUT", $"/profiles/{Admin}/preferences", """{"autoplay":false}"""), (operation, method, path, body));
        Assert.Contains(heard, c => c.Group == ReplicaGroup.Household && c.Names("account", new RowKey(Admin)));
    }
}
