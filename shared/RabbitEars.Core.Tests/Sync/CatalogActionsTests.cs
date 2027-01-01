using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>The catalog's writes: each applied to the replica and queued as the request the server replays.</summary>
public class CatalogActionsTests
{
    private static readonly ManualTime Time = new(new DateTimeOffset(2027, 1, 2, 0, 0, 0, TimeSpan.Zero));

    private static ActionQueue Queue(Replica replica) =>
        new(replica, new FakeServer().Connect(), null, null, () => Task.Delay(Timeout.Infinite), Time);

    private static Task<T> Read<T>(Replica replica, string sql, Func<Microsoft.Data.Sqlite.SqliteDataReader, T> read, params object?[] args) =>
        replica.ReadAsync(db => db.Rows(sql, read, args).Single());

    [Fact]
    public async Task MarkingAShowMarksEachEpisodeInOneQueuedBatch()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var heard = Heard(replica);

        Assert.Equal([Watched, Next], await Queue(replica).PutWatchStatesAsync(true, [Show], Admin));

        // The watched one keeps its one play; the other counts its first.
        foreach (var (item, plays) in new[] { (Watched, 1L), (Next, 1L) })
            Assert.Equal((1L, plays, Time.GetUtcNow().ToUnixTimeMilliseconds()), await Read(replica,
                "SELECT watched, play_count, changed_at FROM watch_state WHERE account_id = ?1 AND item_id = ?2", r => (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)), Admin, item));
        var (operation, method, path, body) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("putWatchStates", "PUT", $"/profiles/{Admin}/watch-state/batch"), (operation, method, path));
        using var json = JsonDocument.Parse(body!);
        Assert.Equal([Watched, Next], json.RootElement.GetProperty("itemIds").EnumerateArray().Select(e => e.GetGuid()));
        Assert.True(json.RootElement.GetProperty("watched").GetBoolean());
        var change = Assert.Single(heard);
        Assert.Equal(ReplicaGroup.Watched, change.Group);
        Assert.True(change.Names("watch_state", new RowKey(Admin, Next)));
    }

    [Fact]
    public async Task MarkingAChannelInABatchMarksEachOfItsVideos()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var (channel, first, second) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await Seed(replica, db =>
        {
            db.Execute("INSERT INTO item (id, library_id, kind, parsed_title) SELECT ?1, library_id, 'channel', 'Channel' FROM item WHERE id = ?2", channel, Started);
            foreach (var video in new[] { first, second })
                db.Execute("INSERT INTO item (id, library_id, parent_id, kind, parsed_title) SELECT ?1, library_id, ?3, 'video', 'Video' FROM item WHERE id = ?2", video, Started, channel);
        });

        Assert.Equal(new[] { first, second }.Order(), (await Queue(replica).PutWatchStatesAsync(true, [channel], Admin)).Order());

        var (_, _, _, body) = Assert.Single(Queued(scratch.Folder));
        using var json = JsonDocument.Parse(body!);
        Assert.Equal(new[] { first, second }.Order(), json.RootElement.GetProperty("itemIds").EnumerateArray().Select(e => e.GetGuid()).Order());
    }

    [Fact]
    public async Task AMarkThatWouldBeRefusedQueuesNothing()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var album = Guid.CreateVersion7();
        await Seed(replica, db => db.Execute("INSERT INTO item (id, library_id, kind, parsed_title) SELECT ?1, library_id, 'album', 'Album' FROM item WHERE id = ?2", album, Started));
        var queue = Queue(replica);

        Assert.Equal(WatchRefusalException.NotFound.Message,
            (await Assert.ThrowsAsync<WatchRefusalException>(() => queue.PutWatchStatesAsync(true, [Started, Show], Kid))).Message);
        Assert.Equal(WatchRefusalException.NotWatchable.Message,
            (await Assert.ThrowsAsync<WatchRefusalException>(() => queue.PutWatchStatesAsync(true, [album], Admin))).Message);
        Assert.Empty(Queued(scratch.Folder));
    }

    [Fact]
    public async Task DismissingTakesAStartedItemOutOfProgressAndKeepsTheRest()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;

        await Queue(replica).DismissWatchStateAsync(Started, Admin);

        Assert.Equal((0L, 0L, true), await Read(replica,
            "SELECT position_ms, watched, edition_id IS NOT NULL FROM watch_state WHERE account_id = ?1 AND item_id = ?2", r => (r.GetInt64(0), r.GetInt64(1), r.GetBoolean(2)), Admin, Started));
        var (operation, method, path, _) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("dismissWatchState", "DELETE"), (operation, method));
        Assert.StartsWith($"/profiles/{Admin}/watch-state/{Started}/position?at=", path);
    }

    [Fact]
    public async Task AStarLandsInTheTableOfWhatItStars()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var collection = Guid.CreateVersion7();
        await Seed(replica, db => db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Lanterns')", collection));
        var queue = Queue(replica);

        await queue.PutFavoriteAsync(Started, Admin);
        await queue.PutFavoriteAsync(collection, Admin);
        Assert.Equal([Started, collection], (await replica.ReadAsync(db => CatalogRows.Favorites(db, Admin))).Order());
        Assert.Equal(1, await replica.ReadAsync(db => db.Long("SELECT count(*) FROM favorite_collection WHERE collection_id = ?1", collection)));

        await queue.DeleteFavoriteAsync(Started, Admin);
        Assert.False(await replica.ReadAsync(db => CatalogRows.IsFavorite(db, Admin, Started)));
        Assert.True(await replica.ReadAsync(db => CatalogRows.IsFavorite(db, Admin, collection)));
        Assert.Equal([("putFavorite", "PUT", Started), ("putFavorite", "PUT", collection), ("deleteFavorite", "DELETE", Started)],
            Queued(scratch.Folder).Select(q => (q.Operation, q.Method, Guid.Parse(q.Path.Split('/', '?')[4]))));
    }

    [Fact]
    public async Task AnAudienceClearedFallsBackToTheRating()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var queue = Queue(replica);
        Task<(string?, string?)> Audience() => Read(replica, "SELECT audience, shown_audience FROM item WHERE id = ?1",
            r => (r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)), Show);

        await queue.SetAudienceAsync(Api.Models.Audience.Kids, Show, Admin);
        Assert.Equal(("kids", "kids"), await Audience());
        await queue.SetAudienceAsync(null, Show, Admin);
        // TV-PG.
        Assert.Equal((null, "everyone"), await Audience());

        Assert.Equal([("setAudience", "PUT", $"/items/{Show}/audience"), ("clearAudience", "DELETE", $"/items/{Show}/audience")],
            Queued(scratch.Folder).Select(q => (q.Operation, q.Method, q.Path)));
    }

    [Fact]
    public async Task ACollectionPlaceChangedLaterOutlivesAnOlderMove()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var collection = Guid.CreateVersion7();
        var now = Time.GetUtcNow().ToUnixTimeMilliseconds();
        var queue = Queue(replica);
        Task<(long, long, long)> Place() => Read(replica, "SELECT seq, started_at, changed_at FROM collection_progress WHERE collection_id = ?1",
            r => (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)), collection);

        // A skip past the last row lands on no movie; a later move keeps the run's start.
        await queue.MoveCollectionProgressAsync(Admin, collection, 2, Started, skip: true);
        Assert.Null(await replica.ReadAsync(db => db.Rows("SELECT item_id FROM collection_progress", r => ReplicaRows.Id(r, "item_id")).Single()));
        await Seed(replica, db => db.Execute("UPDATE collection_progress SET started_at = 5"));
        await queue.MoveCollectionProgressAsync(Admin, collection, 1, Started);
        Assert.Equal((1L, 5L, now), await Place());

        await Seed(replica, db => db.Execute("UPDATE collection_progress SET changed_at = ?1", now + 1));
        await queue.MoveCollectionProgressAsync(Admin, collection, 0, Started, restart: true);
        await queue.ClearCollectionProgressAsync(Admin, collection);
        Assert.Equal((1L, 5L, now + 1), await Place());
        Assert.Equal(["putCollectionProgress", "putCollectionProgress", "putCollectionProgress", "deleteCollectionProgress"], Queued(scratch.Folder).Select(q => q.Operation));
    }
}
