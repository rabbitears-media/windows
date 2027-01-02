using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>
/// A show's run and what ends or moves it, applied to the replica as the server applies it and queued
/// with the new parameters only for a server whose last known features list them.
/// </summary>
public class RunActionsTests
{
    private static readonly ManualTime Time = new(new DateTimeOffset(2027, 1, 3, 0, 0, 0, TimeSpan.Zero));
    private static readonly Guid Third = Guid.Parse("01a2d45c-7110-7000-8000-000000000003");

    private static ActionQueue Queue(Replica replica, FakeServer? server = null, params string[] features) =>
        new(replica, (server ?? new FakeServer()).Connect(), null, null, () => Task.Delay(Timeout.Infinite), Time, () => new ServerFeatures(features));

    /// <summary>The recorded show has its run at Next, after Watched; a third episode follows it.</summary>
    private static async Task<Replica> Adopted(Scratch scratch)
    {
        var replica = SyncKit.Adopted(scratch.Folder);
        replica.Viewer = Admin;
        await Seed(replica, db => db.Execute("""
            INSERT INTO item (id, library_id, parent_id, kind, parsed_title, episode_number, added_at)
            SELECT ?1, library_id, parent_id, 'episode', 'Three', 3, added_at FROM item WHERE id = ?2
            """, Third, Next));
        return replica;
    }

    private static Task<(Guid? Item, long Seq)?> Run(Replica replica) => replica.ReadAsync(db => Runs.Run(db, Admin, "show_progress", "show_id", Show));

    private static (string Path, JsonElement Body) Only(Scratch scratch, string operation)
    {
        var (_, _, path, body) = Assert.Single(Queued(scratch.Folder), a => a.Operation == operation);
        return (path, body is null ? default : JsonDocument.Parse(body).RootElement);
    }

    [Fact]
    public async Task APutShowRunMovesTheRunAndIsQueuedOnlyForAServerWithRuns()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);

        await Queue(replica).PutShowRunAsync(Admin, Show, Watched);
        Assert.Empty(Queued(scratch.Folder));
        Assert.Equal(Next, (await Run(replica))!.Value.Item);

        await Queue(replica, null, ServerFeatures.ShowRuns).PutShowRunAsync(Admin, Show, Watched);
        Assert.Equal((Watched, 0L), (await Run(replica))!.Value);
        var (path, body) = Only(scratch, "putShowRun");
        Assert.Equal($"/profiles/{Admin}/shows/{Show}/run", path);
        Assert.Equal(Watched, body.GetProperty("episodeId").GetGuid());
        Assert.Equal(Time.GetUtcNow(), body.GetProperty("at").GetDateTimeOffset());
    }

    [Fact]
    public async Task AnEpisodeOutsideTheRunsOrderMovesNothing()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);

        await Queue(replica, null, ServerFeatures.ShowRuns).PutShowRunAsync(Admin, Show, Started);

        Assert.Equal(Next, (await Run(replica))!.Value.Item);
    }

    [Fact]
    public async Task DismissEndsTheRunsAtTheItemWithNoPositionAndSendsEndRunsOnlyToAServerWithRuns()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);

        await Queue(replica).DismissWatchStateAsync(Next, Admin);
        Assert.Equal(Next, (await Run(replica))!.Value.Item);
        Assert.DoesNotContain("endRuns", Only(scratch, "dismissWatchState").Path);

        await Queue(replica, null, ServerFeatures.ShowRuns).DismissWatchStateAsync(Next, Admin);
        Assert.Null(await Run(replica));
        Assert.Contains("endRuns=true", Queued(scratch.Folder).Last().Path);
    }

    [Fact]
    public async Task DismissLeavesARunAtAnotherItem()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);

        await Queue(replica, null, ServerFeatures.ShowRuns).DismissWatchStateAsync(Watched, Admin);

        Assert.Equal(Next, (await Run(replica))!.Value.Item);
    }

    [Fact]
    public async Task DeletingAShowsRunClearsTheResumePositionOfItsEpisodeAndKeepsTheMarks()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);
        await Seed(replica, db => db.Execute($"UPDATE {ReplicaPeople.Stored("watch_state")} SET position_ms = 0 WHERE item_id = ?1", Watched));
        await Queue(replica).PutWatchStateAsync(false, 600_000, null, Next, Admin);
        var queue = Queue(replica, null, ServerFeatures.ShowRuns);

        await queue.DeleteShowRunAsync(Admin, Show);

        Assert.Null(await Run(replica));
        Assert.Equal(0L, await replica.ReadAsync(db => db.Long("SELECT position_ms FROM watch_state WHERE account_id = ?1 AND item_id = ?2", Admin, Next)));
        var (path, _) = Only(scratch, "deleteShowRun");
        Assert.Contains("clearPosition=true", path);
        Assert.Equal(1L, await replica.ReadAsync(db => db.Long("SELECT watched FROM watch_state WHERE account_id = ?1 AND item_id = ?2", Admin, Watched)));
    }

    [Fact]
    public async Task DeletingARunQueuesNothingForAServerWithoutRuns()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);

        await Queue(replica).DeleteShowRunAsync(Admin, Show);

        Assert.Empty(Queued(scratch.Folder));
        Assert.Equal(Next, (await Run(replica))!.Value.Item);
    }

    [Fact]
    public async Task MarkingTheCurrentEpisodeWatchedByHandMovesTheRunOnAndMarkingAnotherDoesNot()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);
        var queue = Queue(replica, null, ServerFeatures.ShowRuns);

        await queue.PutWatchStateAsync(true, Watched, Admin);
        Assert.Equal(Next, (await Run(replica))!.Value.Item);
        await queue.PutWatchStateAsync(false, Next, Admin);
        Assert.Equal(Next, (await Run(replica))!.Value.Item);
        await queue.PutWatchStateAsync(true, Next, Admin);
        Assert.Equal((Third, 2L), (await Run(replica))!.Value);
    }

    [Fact]
    public async Task MarkingEveryEpisodeMovesTheRunPastThemAll()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);

        await Queue(replica, null, ServerFeatures.ShowRuns).PutWatchStatesAsync(true, [Show], Admin);

        Assert.Equal((null, Runs.Ended), (await Run(replica))!.Value);
    }

    [Fact]
    public async Task AServerWithoutRunsLeavesTheRunWhereItIs()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);

        await Queue(replica).PutWatchStateAsync(true, Next, Admin);

        Assert.Equal(Next, (await Run(replica))!.Value.Item);
    }

    [Fact]
    public async Task FinishingAnEpisodeAtItsRunMovesTheRunOn()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);

        await Queue(replica, null, ServerFeatures.ShowRuns).RecordPlayAsync(Next, null, Time.GetUtcNow(), Admin);

        Assert.Equal((Third, 2L), (await Run(replica))!.Value);
    }

    [Theory]
    [InlineData(false, 6_000, true)]
    [InlineData(false, 4_000, false)]
    [InlineData(true, 6_000, false)]
    public async Task AnUnwatchedEpisodePlayedForFiveSecondsPutsTheRunAtItAndAWatchedOneDoesNot(bool watched, long positionMs, bool moves)
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);

        await Queue(replica, null, ServerFeatures.ShowRuns).PutWatchStateAsync(watched, positionMs, null, Third, Admin);

        Assert.Equal(moves ? Third : Next, (await Run(replica))!.Value.Item);
    }

    [Fact]
    public async Task APlayedEpisodeMovesNoRunOnAServerWithoutRuns()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);

        await Queue(replica).PutWatchStateAsync(false, 6_000, null, Third, Admin);

        Assert.Equal(Next, (await Run(replica))!.Value.Item);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AContainersProgressIsClearedWithItsPositionOnlyForAServerWithRuns(bool runs)
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);
        var queue = Queue(replica, null, runs ? [ServerFeatures.ShowRuns] : []);
        var (playlist, collection) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        await queue.ClearPlaylistProgressAsync(Admin, playlist);
        await queue.ClearCollectionProgressAsync(Admin, collection);

        var paths = Queued(scratch.Folder).Select(a => a.Path).ToList();
        Assert.Equal(2, paths.Count);
        Assert.All(paths, p => Assert.Equal(runs, p.Contains("clearPosition=true")));
    }

    private static readonly Guid Saga = Guid.Parse("01a2d45c-7111-7000-8000-000000000001");
    private static readonly Guid[] Films = [.. Enumerable.Range(1, 3).Select(n => Guid.Parse($"01a2d45c-7112-7000-8000-00000000000{n}"))];

    /// <summary>A collection of three films, 2001 to 2003, and a playlist of the first two, each with a run at the first.</summary>
    private static async Task<Replica> WithContainers(Scratch scratch, Guid playlist)
    {
        var replica = await Adopted(scratch);
        await Seed(replica, db =>
        {
            for (var i = 0; i < 3; i++) PlayerRowsTests.Movie(db, Films[i], $"Film {i}", 2001 + i);
            db.Execute("INSERT INTO collection (id, tmdb_id, name, overview) VALUES (?1, 1, 'Saga', '')", Saga);
            foreach (var film in Films) db.Execute("INSERT INTO collection_movie VALUES (?1, ?2)", Saga, film);
            PlayerRowsTests.Playlist(db, playlist, "Mix", Films[0], Films[1]);
            db.Execute($"INSERT INTO {ReplicaPeople.Stored("collection_progress")} VALUES (?1, ?2, ?3, 0, 1, 1)", Admin, Saga, Films[0]);
            db.Execute($"INSERT INTO {ReplicaPeople.Stored("playlist_progress")} (account_id, playlist_id, item_id, seq, started_at, changed_at) VALUES (?1, ?2, ?3, 0, 1, 1)", Admin, playlist, Films[0]);
        });
        return replica;
    }

    private static Task<List<(Guid? Item, long Seq)>> Anchors(Replica replica, string table) =>
        replica.ReadAsync(db => db.Rows($"SELECT item_id, seq FROM {table} WHERE account_id = ?1", r => (ReplicaRows.Id(r, "item_id"), ReplicaRows.Long(r, "seq") ?? 0), Admin));

    [Fact]
    public async Task MarkingAFilmWatchedMovesTheCollectionsAndThePlaylistsRunsOnPastEveryFilmMarked()
    {
        using var scratch = new Scratch();
        var playlist = Guid.CreateVersion7();
        using var replica = await WithContainers(scratch, playlist);
        var queue = Queue(replica, null, ServerFeatures.ShowRuns);

        await queue.PutWatchStateAsync(true, Films[0], Admin);
        Assert.Equal([(Films[1], 1L)], await Anchors(replica, ReplicaPeople.Stored("collection_progress")));
        Assert.Equal([(Films[1], 1L)], await Anchors(replica, ReplicaPeople.Stored("playlist_progress")));

        await queue.PutWatchStatesAsync(true, [Films[1], Films[2]], Admin);
        Assert.Equal([(null, 3L)], await Anchors(replica, ReplicaPeople.Stored("collection_progress")));
        // The playlist has no third row: its run is over too.
        Assert.Equal([(null, 2L)], await Anchors(replica, ReplicaPeople.Stored("playlist_progress")));
    }

    [Fact]
    public async Task DismissingTheCurrentFilmEndsTheRunsOfItsCollectionAndPlaylist()
    {
        using var scratch = new Scratch();
        var playlist = Guid.CreateVersion7();
        using var replica = await WithContainers(scratch, playlist);

        await Queue(replica, null, ServerFeatures.ShowRuns).DismissWatchStateAsync(Films[0], Admin);

        Assert.Empty(await Anchors(replica, ReplicaPeople.Stored("collection_progress")));
        Assert.Empty(await Anchors(replica, ReplicaPeople.Stored("playlist_progress")));
        Assert.Equal(["dismissWatchState"], Queued(scratch.Folder).Select(a => a.Operation));
    }

    [Fact]
    public async Task ABatchWithTheNewParametersClaimsTheReplayFloor()
    {
        using var scratch = new Scratch();
        using var replica = await Adopted(scratch);
        var server = new FakeServer().On("POST", "/sync/actions", sent => FakeServer.Answer(200, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["results"] = sent.Json.GetProperty("actions").EnumerateArray().Select(a => new Dictionary<string, object> { ["id"] = a.GetProperty("id").GetGuid(), ["result"] = "accepted" }).ToList(),
        })));
        var queue = Queue(replica, server, ServerFeatures.ShowRuns, ServerFeatures.SubtitleMode);

        await queue.DismissWatchStateAsync(Next, Admin);
        await queue.PutShowRunAsync(Admin, Show, Watched);
        Assert.Equal(FlushResult.Done, await queue.FlushAsync());

        var sent = server.Sent("POST", "/sync/actions").Single().Json;
        Assert.Equal("0.60.0", sent.GetProperty("apiVersion").GetString());
        Assert.Equal(["dismissWatchState", "putShowRun"], sent.GetProperty("actions").EnumerateArray().Select(a => a.GetProperty("operationId").GetString()));
        Assert.Contains("endRuns=true", sent.GetProperty("actions")[0].GetProperty("path").GetString());
    }
}
