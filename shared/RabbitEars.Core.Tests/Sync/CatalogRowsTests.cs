using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Serialization;
using Microsoft.Kiota.Serialization.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>
/// The rows a screen reads from the replica against the answers the same seeded server recorded for
/// the same rows, read through the real client.
/// </summary>
public class CatalogRowsTests
{
    public static TheoryData<string> Sets => [.. Contract.Sets];

    /// <summary>The current set's show, its season, and the episode after <see cref="SyncKit.Watched"/>; the kid may open none of them.</summary>
    internal static readonly Guid Show = Guid.Parse("01a2d45c-7108-7aea-bcd3-da20f7abb5d0");

    internal static readonly Guid Season = Guid.Parse("01a2d45c-7109-7b3b-933a-2d36abe6ebee");

    internal static readonly Guid Next = Guid.Parse("01a2d45c-710e-70ca-bf0a-7933e2824286");

    internal static Task Seed(Replica replica, Action<SqliteConnection> body) => replica.WriteAsync(db =>
    {
        body(db);
        return (0, ReplicaChanges.None);
    });

    static CatalogRowsTests()
    {
        // The JSON the generated client registers for itself when built.
        ApiClientBuilder.RegisterDefaultSerializer<JsonSerializationWriterFactory>();
        ApiClientBuilder.RegisterDefaultDeserializer<JsonParseNodeFactory>();
    }

    /// <summary>A set's recorded ids: the active profile, and the rows its listings and getItem answers name.</summary>
    private sealed record Recorded(string Set, Guid Profile, Guid Library, Guid Movie, Guid Show, Guid Season)
    {
        public static Recorded Of(string set)
        {
            using var manifest = JsonDocument.Parse(Contract.Read(set, "manifest.json"));
            var paths = manifest.RootElement.GetProperty("files").EnumerateArray()
                .ToDictionary(f => f.GetProperty("file").GetString()!, f => f.GetProperty("path").GetString()!);
            Guid Last(string file) => Guid.Parse(paths[file].Split('/', '=')[^1]);
            using var me = JsonDocument.Parse(Contract.Read(set, "getMe.json"));
            return new(set, me.RootElement.GetProperty("activeProfileId").GetGuid(), Last("listItems-library.json"), Last("getItem-movie.json"),
                Last("getItem-show.json"), Last("listItems-episodes.json"));
        }
    }

    /// <summary>
    /// A recorded answer as the client parses it. Read from its file: the contract server routes by
    /// path alone, so every listItems answer would be the last one recorded.
    /// </summary>
    private static Task<T?> Answer<T>(string set, string file, ParsableFactory<T> factory) where T : IParsable =>
        KiotaJsonSerializer.DeserializeAsync(Contract.Read(set, file), factory, TestContext.Current.CancellationToken);

    /// <summary>A listing less the row of a kind this client does not know, which the future set adds to its answers alone.</summary>
    private static IEnumerable<Item> Known(ItemPage? page) => page!.Items!.Where(i => i.Kind is not null);

    /// <summary>A model as the client writes it, less what the rows layer leaves to other reads.</summary>
    private static async Task<JsonNode> Json(IParsable model, params string[] without)
    {
        var node = JsonNode.Parse(await KiotaJsonSerializer.SerializeAsStringAsync(model))!.AsObject();
        foreach (var name in without) node.Remove(name);
        Unknown(node);
        return node;
    }

    /// <summary>Drops the future set's field the client keeps only as additional data, which no replica row carries.</summary>
    private static void Unknown(JsonNode? node)
    {
        if (node is JsonObject o)
        {
            o.Remove("futureField");
            foreach (var (_, child) in o) Unknown(child);
        }
        else if (node is JsonArray a)
            foreach (var child in a) Unknown(child);
    }

    private static async Task<JsonNode> Json<T>(IEnumerable<T> models) where T : IParsable =>
        new JsonArray([.. await Task.WhenAll(models.Select(m => Json(m)))]);

    private static void Same(JsonNode expected, JsonNode actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"expected {expected.ToJsonString()}\nactual   {actual.ToJsonString()}");

    [Theory]
    [MemberData(nameof(Sets))]
    public async Task ItemsReadAsTheServerListsAndAnswersThem(string set)
    {
        var ids = Recorded.Of(set);
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder, set);
        replica.Viewer = ids.Profile;

        var library = await Answer(set, "listItems-library.json", ItemPage.CreateFromDiscriminatorValue);
        Same(await Json(Known(library)), await Json(await replica.ReadAsync(db =>
            ReplicaRows.Items(db, ids.Profile, $"i.library_id = ?2 AND i.kind IN ('movie', 'show') AND i.id {ReplicaRows.BrowsedBy}", ids.Library))));

        // A movie's collections come from its own read, as the replica clients draw them.
        foreach (var (file, id) in new[] { ("getItem-movie.json", ids.Movie), ("getItem-show.json", ids.Show) })
            Same(await Json((await Answer(set, file, Item.CreateFromDiscriminatorValue))!, "collections"),
                await Json((await replica.ReadAsync(db => CatalogRows.Item(db, ids.Profile, id)))!));

        var seasons = await Answer(set, "listItems-seasons.json", ItemPage.CreateFromDiscriminatorValue);
        Same(await Json(Known(seasons)), await Json(await replica.ReadAsync(db => CatalogRows.Children(db, ids.Profile, ids.Show))));
        var episodes = await Answer(set, "listItems-episodes.json", ItemPage.CreateFromDiscriminatorValue);
        Same(await Json(Known(episodes)), await Json(await replica.ReadAsync(db => CatalogRows.Children(db, ids.Profile, ids.Season))));
    }

    [Theory]
    [MemberData(nameof(Sets))]
    public async Task WatchStatesAndShowProgressReadAsTheServerAnswersThem(string set)
    {
        var ids = Recorded.Of(set);
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder, set);
        replica.Viewer = ids.Profile;

        var states = await Answer(set, "listWatchStates.json", WatchStatePage.CreateFromDiscriminatorValue);
        Same(await Json(states!.Items!.OrderBy(s => s.ItemId)),
            await Json((await replica.ReadAsync(db => ReplicaRows.WatchStates(db, ids.Profile))).OrderBy(s => s.ItemId)));
        var named = await replica.ReadAsync(db => ReplicaRows.WatchStates(db, ids.Profile, [ids.Movie]));
        Same(await Json(states.Items!.Where(s => s.ItemId == ids.Movie)), await Json(named));

        var progress = await Answer(set, "getShowProgress.json", ShowProgress.CreateFromDiscriminatorValue);
        Same(await Json(progress!), await Json(Assert.Single(await replica.ReadAsync(db => CatalogRows.ShowProgress(db, ids.Profile, [ids.Show], runs: set != "0.60.0")))));
        Same(await Json(progress!), await Json(Assert.Single(await replica.ReadAsync(db => CatalogRows.ShowProgress(db, ids.Profile, runs: set != "0.60.0")))));
    }

    /// <summary>The show's button as the replica reads it, with the files of the episodes named gone, and the run at where.</summary>
    private static async Task<(PlayButton? Show, PlayButton? Season)> ButtonAsync(Replica replica, Guid? runAt, params Guid[] gone)
    {
        await Seed(replica, db =>
        {
            foreach (var episode in new[] { Watched, Next })
            {
                var (edition, file) = (Guid.CreateVersion7(), Guid.CreateVersion7());
                db.Execute("INSERT INTO edition (id, item_id) VALUES (?1, ?2)", edition, episode);
                db.Execute("INSERT INTO media_file (id, missing_at) VALUES (?1, ?2)", file, gone.Contains(episode) ? 1 : null);
                db.Execute("INSERT INTO edition_file VALUES (?1, ?2)", edition, file);
            }
            db.Execute($"DELETE FROM {ReplicaPeople.Stored("show_progress")}");
            if (runAt is { } at)
                db.Execute($"INSERT INTO {ReplicaPeople.Stored("show_progress")} VALUES (?1, ?2, ?3, ?4, 1, 1)", Admin, Show, at, at == Watched ? 0 : 1);
        });
        var progress = (await replica.ReadAsync(db => CatalogRows.ShowProgress(db, Admin, [Show], runs: true))).Single();
        return (progress.PlayButton, progress.SeasonProgress?.Single().PlayButton);
    }

    [Theory]
    [InlineData("none", PlayButtonState.Partly_watched, "next")]
    [InlineData("run", PlayButtonState.Active_run, "next")]
    [InlineData("run-at-watched", PlayButtonState.Active_run, "watched")]
    public async Task AButtonIsTheRunsEpisodeElseTheFirstUnwatchedOfTheEpisodesOnDisk(string case_, PlayButtonState state, string plays)
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;

        var (show, season) = await ButtonAsync(replica, case_ == "none" ? null : case_ == "run" ? Next : Watched);

        Assert.Equal((state, plays == "next" ? Next : Watched), (show!.State, show.EpisodeId));
        Assert.Equal((show.State, show.EpisodeId), (season!.State, season.EpisodeId));
    }

    [Fact]
    public async Task ARunAtAnEpisodeWhoseFileIsGoneIsAtTheFirstOnDiskAfterIt()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;

        var (show, _) = await ButtonAsync(replica, Watched, gone: Watched);

        Assert.Equal((PlayButtonState.Active_run, Next), (show!.State, show.EpisodeId));
    }

    [Fact]
    public async Task WithNothingOnAfterTheRunOnDiskTheButtonRewatchesAndWithNothingOnDiskThereIsNone()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;

        var (ended, _) = await ButtonAsync(replica, Next, gone: Next);
        Assert.Equal((PlayButtonState.All_watched, Watched), (ended!.State, ended.EpisodeId));

        await Seed(replica, db => db.Execute("UPDATE media_file SET missing_at = 1"));
        var progress = (await replica.ReadAsync(db => CatalogRows.ShowProgress(db, Admin, [Show], runs: true))).Single();
        Assert.Null(progress.PlayButton);
        Assert.Null(progress.SeasonProgress!.Single().PlayButton);
    }

    [Fact]
    public async Task WithoutRunsTheReplicaSendsNoButton()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;

        var progress = (await replica.ReadAsync(db => CatalogRows.ShowProgress(db, Admin, [Show]))).Single();

        Assert.Null(progress.PlayButton);
    }

    [Fact]
    public async Task AProfileReadsOnlyWhatItMayOpen()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Kid;
        await Seed(replica, db =>
        {
            foreach (var item in new[] { Started, Watched })
            {
                db.Execute($"INSERT INTO {ReplicaPeople.Stored("watch_state")} VALUES (?1, ?2, 5, 0, 0, 1, 1, NULL)", Kid, item);
                db.Execute($"INSERT INTO {ReplicaPeople.Stored("favorite")} VALUES (?1, ?2, 1)", Kid, item);
            }
        });

        await replica.ReadAsync(db =>
        {
            Assert.Equal([Started], ReplicaRows.ItemsByIds(db, Kid, [Show, Started, Watched]).Select(i => i.Id!.Value));
            Assert.Null(CatalogRows.Item(db, Kid, Show));
            Assert.Empty(CatalogRows.Children(db, Kid, Show));
            Assert.Null(CatalogRows.Credits(db, Kid, Show));
            Assert.NotNull(CatalogRows.Credits(db, Kid, Started));
            Assert.Equal([Started], ReplicaRows.WatchStates(db, Kid).Select(w => w.ItemId!.Value));
            Assert.Empty(ReplicaRows.WatchStates(db, Kid, [Watched]));
            Assert.Empty(CatalogRows.ShowProgress(db, Kid));
            Assert.Empty(CatalogRows.ShowProgress(db, Kid, [Show]));
            Assert.Equal([Started], CatalogRows.Favorites(db, Kid));
            Assert.False(CatalogRows.IsFavorite(db, Kid, Watched));
            return 0;
        });
    }

    [Fact]
    public async Task OneItemIsLookedUpByItsKeyNotByScanningTheLibrary()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var plan = await replica.ReadAsync(db => string.Join("\n", db.Rows(
            $"EXPLAIN QUERY PLAN SELECT 1 FROM item i WHERE i.id = ?2 AND {ReplicaRows.Seen("i.id")}", r => r.GetString(3), Kid, Started)));
        Assert.DoesNotContain("SCAN item", plan);
    }

    [Fact]
    public async Task CreditsListTheCastThenTheCrewEachInOrder()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        await Seed(replica, db =>
        {
            foreach (var (name, kind, position, character, job) in new[] { ("Lee", "crew", 0, (string?)null, "Director"), ("Ann", "cast", 1, "Keeper", null), ("Bo", "cast", 0, "Lamp", null) })
            {
                var person = Guid.CreateVersion7();
                db.Execute("INSERT INTO person (id, name, profile_path) VALUES (?1, ?2, ?3)", person, name, $"/{name}.jpg");
                db.Execute("INSERT INTO credit (id, item_id, person_id, kind, character, job, position) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7)",
                    Guid.CreateVersion7(), Started, person, kind, character, job, position);
            }
        });

        var credits = (await replica.ReadAsync(db => CatalogRows.Credits(db, Admin, Started)))!;

        Assert.Equal([("Bo", "Lamp", "/Bo.jpg"), ("Ann", "Keeper", "/Ann.jpg")], credits.Cast!.Select(c => (c.Name, c.Character, c.ProfilePath)));
        Assert.Equal([("Lee", "Director")], credits.Crew!.Select(c => (c.Name, c.Job)));
    }

    [Fact]
    public async Task EditionsNameTheirCutsAndPickTheDefault()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var standard = Guid.Parse("01a2d45c-7107-7410-b693-9e60d4a6917d");
        var (longer, directors, empty) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await Seed(replica, db =>
        {
            foreach (var (edition, tag, runtime, missing, height) in new[] { (longer, (string?)null, 7_230_000, (long?)1, 480), (directors, "Director's Cut", 8_000_000, null, 1080) })
            {
                var file = Guid.CreateVersion7();
                db.Execute("INSERT INTO edition (id, item_id, tag, runtime_ms) VALUES (?1, ?2, ?3, ?4)", edition, Started, tag, runtime);
                db.Execute("INSERT INTO media_file (id, size_bytes, missing_at) VALUES (?1, 1, ?2)", file, missing);
                db.Execute("INSERT INTO edition_file VALUES (?1, ?2)", edition, file);
                db.Execute("INSERT INTO track (id, media_file_id, stream_index, kind, width, height) VALUES (?1, ?2, 0, 'video', ?3, ?4)", Guid.CreateVersion7(), file, height * 16 / 9, height);
            }
            db.Execute("INSERT INTO edition (id, item_id, runtime_ms) VALUES (?1, ?2, 1)", empty, Started);
        });

        var editions = await replica.ReadAsync(db => CatalogRows.Editions(db, Started));

        Assert.Equal([(standard, "90-minute cut", true), (longer, "121-minute cut", false), (directors, "Director's Cut", false)],
            editions.Select(e => (e.Id!.Value, e.Name, e.IsDefault!.Value)));
        Assert.Equal([true], editions[1].Copies!.Select(c => c.Unavailable == true));
        Assert.Equal([("1080p", (bool?)null)], editions[2].Copies!.Select(c => (c.Quality, c.Unavailable)));
        Assert.Equal("121-minute cut", await replica.ReadAsync(db => CatalogRows.EditionName(db, Started, longer)));
        await Seed(replica, db => db.Execute("DELETE FROM edition WHERE id IN (?1, ?2)", longer, directors));
        Assert.Null(await replica.ReadAsync(db => CatalogRows.EditionName(db, Started, standard)));
    }

    /// <summary>The admin's states over the show's two episodes: watched, position and last played of each.</summary>
    public static TheoryData<bool, long, long, bool, long, long, string> Plays => new()
    {
        // Watched the first: the next.
        { true, 0, 1, false, 0, 0, "next" },
        // Partway into the second after watching the first: the second.
        { true, 0, 1, false, 5, 2, "next" },
        // Partway into the first, the second watched since: the one in progress.
        { false, 5, 1, true, 0, 2, "first" },
        // Both watched, the second last: the special after it, as episodes carry no season number to hold specials back.
        { true, 0, 1, true, 0, 2, "special" },
        // Neither played: the first.
        { false, 0, 0, false, 0, 0, "first" },
    };

    [Theory]
    [MemberData(nameof(Plays))]
    public async Task ShowProgressCountsEveryEpisodeAndNamesTheOnePlayStarts(bool firstWatched, long firstAt, long firstPlayed, bool nextWatched, long nextAt, long nextPlayed, string target)
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var (specials, special) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Seed(replica, db =>
        {
            db.Execute($"DELETE FROM {ReplicaPeople.Stored("watch_state")} WHERE item_id IN (?1, ?2)", Watched, Next);
            foreach (var (item, watched, at, played) in new[] { (Watched, firstWatched, firstAt, firstPlayed), (Next, nextWatched, nextAt, nextPlayed) })
                if (watched || at > 0 || played > 0)
                    db.Execute($"INSERT INTO {ReplicaPeople.Stored("watch_state")} VALUES (?1, ?2, ?3, ?4, ?4, ?5, ?5, NULL)", Admin, item, at, watched, played);
            // A specials season, which counts its episodes but not itself.
            db.Execute("INSERT INTO item (id, library_id, parent_id, kind, parsed_title, season_number) SELECT ?1, library_id, ?2, 'season', 'Specials', 0 FROM item WHERE id = ?2", specials, Show);
            db.Execute("INSERT INTO item (id, library_id, parent_id, kind, parsed_title, episode_number) SELECT ?1, library_id, ?2, 'episode', 'Special', 1 FROM item WHERE id = ?2", special, specials);
        });

        var progress = Assert.Single(await replica.ReadAsync(db => CatalogRows.ShowProgress(db, Admin, [Show])));

        var watched = (firstWatched ? 1 : 0) + (nextWatched ? 1 : 0);
        Assert.Equal((1, 3, 3 - watched, firstAt + nextAt > 0), (progress.Seasons, progress.Episodes, progress.Unwatched, progress.InProgress));
#pragma warning disable CS0618
        Assert.Equal(target switch { "next" => Next, "special" => special, _ => Watched }, progress.NextEpisodeId);
#pragma warning restore CS0618
        Assert.Equal([(Season, 2), (specials, 1)], progress.SeasonProgress!.Select(s => (s.SeasonId!.Value, s.Episodes!.Value)));
    }
}
