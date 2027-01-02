using System.Text.Json;
using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Format;
using RabbitEars.Core.Music;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Browse;
using RabbitEars.Core.Tests.Music;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests;

/// <summary>A tile's, row's or page's menu read from a real replica, and what its rows queue and open.</summary>
public class ItemMenuTests
{
    /// <summary>The set's admin, or its kid, over a replica of only what seed writes, with the music and YouTube rows, its queue held unsent.</summary>
    private static SignedIn Seeded(Action<SqliteConnection> seed, bool kid = false, FakeServer? server = null, params string[] features)
    {
        var signedIn = R.SignIn(server, kid: kid, time: new ManualTime(), features: features);
        R.Write(signedIn, db =>
        {
            R.Clear(db);
            db.Execute($"""
                DELETE FROM collection_movie; DELETE FROM collection; DELETE FROM {ReplicaPeople.Stored("watch_state")};
                DELETE FROM {ReplicaPeople.Stored("favorite")}; DELETE FROM library WHERE kind IN ('music', 'youtube');
                UPDATE server_info SET metadata_source = 'tmdb', metadata_mode = 'preferred';
                """);
            MusicKit.Seed(db);
            seed(db);
        }).Wait();
        return signedIn;
    }

    private static string[][] Titles(ItemMenu? menu) =>
        [.. menu!.Sections.Select(s => s.Select(e => e.Action == MenuAction.For ? $"For: {e.Checked?.Name}" : e.Title).ToArray())];

    private static MenuEntry Entry(ItemMenu menu, MenuAction action) => menu.Sections.SelectMany(s => s).Single(e => e.Action == action);

    private static List<(string Operation, string Path)> Sent(SignedIn signedIn) =>
        [.. Queued(signedIn.Sync.Replica.Folder).Select(a => (a.Operation, a.Path))];

    private static Card Tile(Route route, string key = "tile") => new(key, "Tile", null, null, CardShape.Poster, WatchSteps.Unwatched, route);

    [Fact]
    public async Task AMovieInProgressLeadsWithResumeThenStartOverAndDismissThenAddAndFor()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Lantern", 2001, audience: "everyone");
            db.Execute("UPDATE item SET audience = NULL WHERE id = ?1", B.Id(10));
            R.State(db, 10, positionMs: 600_000);
        });
        var routes = B.Navigated(signedIn);
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(10))));

        Assert.Equal(
            [
                ["Resume", "Mark as Watched", "Favorite"],
                ["Start over", "Dismiss"],
                ["Add to playlist", "Add to station"],
                ["For: By rating"],
            ],
            Titles(menu));
        Assert.Equal(new AddTarget(PlaylistKind.Movies, B.Id(10)), menu!.Adds);

        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.Play)));
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.StartOver)));
        Assert.Equal([new PlayerRoute(new PlayRequest(B.Id(10))), new PlayerRoute(new PlayRequest(B.Id(10)) { PositionMs = 0 })], routes);

        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.Favorite)));
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.Dismiss)));
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.MarkWatched)));
        Assert.Equal(["putFavorite", "dismissWatchState", "putWatchState"], Sent(signedIn).Select(a => a.Operation));
        var again = await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(10))));
        Assert.Equal(["Play", "Mark as Unwatched", "Unfavorite"], Titles(again)[0]);
    }

    [Fact]
    public async Task OfflinePlayAndStartOverNeedTheServerWhileTheQueuedRowsRun()
    {
        var server = new FakeServer();
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            R.State(db, 10, positionMs: 600_000);
        }, server: server);
        var routes = B.Navigated(signedIn);
        var menu = (await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(10)))))!;
        Assert.False(menu.NeedsServer(Entry(menu, MenuAction.Play)));

        await server.ReachAsync(signedIn, false);

        Assert.Equal([true, true, false, false], new[] { MenuAction.Play, MenuAction.StartOver, MenuAction.Dismiss, MenuAction.Favorite }
            .Select(a => menu.NeedsServer(Entry(menu, a))));
        Assert.Equal(SignedIn.NeedsServer, await menu.RunAsync(Entry(menu, MenuAction.Play)));
        Assert.Equal(SignedIn.NeedsServer, await menu.RunAsync(Entry(menu, MenuAction.StartOver)));
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.Favorite)));
        Assert.Empty(routes);
        Assert.Equal(["putFavorite"], Sent(signedIn).Select(a => a.Operation));
    }

    [Fact]
    public async Task AnEpisodeRowOnItsSeasonGoesToItsShowAndSetsTheShowsFor()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Severance", audience: "kids");
            R.Season(db, 21, 20, 1, 22, 23);
            db.Execute("UPDATE item SET audience = 'everyone' WHERE id = ?1", B.Id(20));
        });
        var routes = B.Navigated(signedIn);
        var season = new ItemViewModel(signedIn, new ItemRoute(B.Id(21)));
        await season.AppearAsync();
        var row = season.Episodes[1];
        var menu = await ItemMenu.ReadAsync(signedIn, row, season);

        Assert.Equal(
            [
                ["Play", "Mark as Watched", "Favorite"],
                ["Go to show", "Add to playlist", "Add to station"],
                ["For: Everyone"],
            ],
            Titles(menu));
        Assert.Null(await menu!.RunAsync(Entry(menu, MenuAction.GoToShow)));
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.Play)));
        Assert.Equal([new ItemRoute(B.Id(20)), new PlayerRoute(row.Play)], routes);

        Assert.Null(await menu.ChooseAsync(ForChoice.Titles[2]));
        Assert.Equal([("setAudience", $"/items/{B.Id(20)}/audience")], Sent(signedIn));
    }

    [Fact]
    public async Task AShowTilePlaysTheEpisodeItsDetailsWouldAndMarksTheWholeShow()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Severance");
            R.Season(db, 21, 20, 1, 22, 23);
            R.State(db, 22, watched: true, lastPlayed: 5);
            R.State(db, 23, positionMs: 60_000, lastPlayed: 6);
        });
        var routes = B.Navigated(signedIn);
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(20))));

        Assert.Equal(["Resume", "Mark as Watched", "Favorite"], Titles(menu)[0]);
        Assert.Equal(["Add to playlist", "Add to station"], Titles(menu)[1]);
        Assert.Null(await menu!.RunAsync(Entry(menu, MenuAction.Play)));
        Assert.Equal([new PlayerRoute(new PlayRequest(B.Id(23)))], routes);
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.MarkWatched)));
        Assert.Equal([("putWatchStates", $"/profiles/{Admin}/watch-state/batch")], Sent(signedIn));
    }

    [Fact]
    public async Task APlayOnAFullyWatchedShowsTileReadsRewatchPlaysItsFirstEpisodeAndSendsItsShowId()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Severance");
            R.Season(db, 21, 20, 1, 22, 23);
            R.State(db, 22, watched: true, lastPlayed: 5);
            R.State(db, 23, watched: true, lastPlayed: 6);
        }, features: "show-runs");
        var routes = B.Navigated(signedIn);
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(20))));

        Assert.Equal(["Rewatch", "Mark as Unwatched", "Favorite"], Titles(menu)[0]);
        Assert.Null(await menu!.RunAsync(Entry(menu, MenuAction.Play)));

        Assert.Equal([new PlayerRoute(new PlayRequest(B.Id(22)) { ShowId = B.Id(20) })], routes);
    }

    [Fact]
    public async Task ASeasonsTileSaysWhatItsButtonDoesAndPlaysForItsShow()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Severance");
            R.Season(db, 21, 20, 1, 22, 23);
            R.State(db, 22, watched: true, lastPlayed: 5);
        }, features: "show-runs");
        var routes = B.Navigated(signedIn);
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(21))));

        Assert.Equal("Continue", Entry(menu!, MenuAction.Play).Title);
        Assert.Null(await menu!.RunAsync(Entry(menu, MenuAction.Play)));
        Assert.Equal([new PlayerRoute(new PlayRequest(B.Id(23)) { ShowId = B.Id(20) })], routes);
    }

    [Fact]
    public async Task AServerWithoutRunsKeepsPlayAndResumeAndNoShowIdOnAShowsTile()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Severance");
            R.Season(db, 21, 20, 1, 22, 23);
            R.State(db, 22, watched: true, lastPlayed: 5);
            R.State(db, 23, watched: true, lastPlayed: 6);
        });
        var routes = B.Navigated(signedIn);
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(20))));

        Assert.Equal("Play", Entry(menu!, MenuAction.Play).Title);
        Assert.Null(await menu!.RunAsync(Entry(menu, MenuAction.Play)));
        Assert.Null(((PlayerRoute)Assert.Single(routes)).Request.ShowId);
    }

    [Fact]
    public async Task AnEpisodeTileOnHomeOrSearchPlaysWithNoShowIdAndOffersDismissOnlyWhereInProgress()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Severance");
            R.Season(db, 21, 20, 1, 22, 23);
            R.State(db, 23, positionMs: 60_000, lastPlayed: 6);
        }, features: "show-runs");
        var routes = B.Navigated(signedIn);
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(23))));
        var idle = await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(22))));

        Assert.Null(await menu!.RunAsync(Entry(menu, MenuAction.Play)));
        Assert.Null(((PlayerRoute)Assert.Single(routes)).Request.ShowId);
        Assert.Contains("Dismiss", Titles(menu).SelectMany(t => t));
        Assert.DoesNotContain("Dismiss", Titles(idle).SelectMany(t => t));
    }

    [Fact]
    public async Task AShowWithAnActiveRunOffersDismissWhichEndsItAndAnIdleOneDoesNot()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Severance");
            R.Season(db, 21, 20, 1, 22, 23);
            db.Execute($"INSERT INTO {ReplicaPeople.Stored("show_progress")} (account_id, show_id, item_id, seq, started_at, changed_at) VALUES (?1, ?2, ?3, 1, 1, 1)",
                Admin, B.Id(20), B.Id(23));
            R.Show(db, 30, "Idle");
            R.Season(db, 31, 30, 1, 32);
        }, features: "show-runs");
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(20))));
        var season = await ItemMenu.ReadAsync(signedIn, new ItemRoute(B.Id(21)), tile: false);
        var idle = await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(30))));

        Assert.Equal("Dismiss", Entry(menu!, MenuAction.DismissRun).Title);
        Assert.Contains("Dismiss", Titles(season).SelectMany(t => t));
        Assert.DoesNotContain("Dismiss", Titles(idle).SelectMany(t => t));
        Assert.Null(await menu!.RunAsync(Entry(menu, MenuAction.DismissRun)));
        Assert.Equal([("deleteShowRun", $"/profiles/{Admin}/shows/{B.Id(20)}/run")], Sent(signedIn).Select(a => (a.Operation, a.Path[..a.Path.IndexOf('?')])));
    }

    [Theory]
    [InlineData(0, false, "Start")]
    [InlineData(1, false, "Continue")]
    [InlineData(2, false, "Rewatch")]
    [InlineData(1, true, "Continue")]
    public async Task ACollectionsPlayReadsStartContinueOrRewatchAndItsPlaceIsDismissed(int watched, bool run, string word)
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "One", 2001);
            R.Movie(db, 11, "Two", 2002);
            R.Collection(db, 600, "Saga", 10, 11);
            for (var i = 0; i < watched; i++) R.State(db, 10 + i, watched: true, lastPlayed: i + 1);
            if (run)
                db.Execute("INSERT INTO collection_progress (account_id, collection_id, item_id, seq, started_at, changed_at) VALUES (?1, ?2, ?3, 1, 1, 1)", Admin, B.Id(600), B.Id(11));
        }, features: "show-runs");
        var routes = B.Navigated(signedIn);
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(new CollectionRoute(B.Id(600))));

        Assert.Equal(word, Entry(menu!, MenuAction.Play).Title);
        Assert.Null(await menu!.RunAsync(Entry(menu, MenuAction.Play)));
        var plays = ((PlayerRoute)Assert.Single(routes)).Request;
        Assert.Equal((B.Id(600), null), (plays.CollectionId, plays.ShowId));
        Assert.Equal(B.Id(watched == 1 ? 11 : 10), plays.ItemId);
        Assert.Equal(run, menu.Sections.SelectMany(s => s).Any(e => e.Action == MenuAction.DismissRun));
        Assert.DoesNotContain(menu.Sections.SelectMany(s => s), e => e.Action == MenuAction.ClearProgress);
    }

    [Fact]
    public async Task AKidGetsNoAddingAndNoFor()
    {
        var signedIn = Seeded(db => R.Movie(db, 10, "Lantern", 2001, audience: "kids"), kid: true);

        Assert.Equal([["Play", "Mark as Watched", "Favorite"]], Titles(await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(10))))));
    }

    [Fact]
    public async Task ACollectionWithAPlaceOffersItsProgressAndSkipsToTheNextMovie()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "One", 2001);
            R.Movie(db, 11, "Two", 2002);
            R.Collection(db, 600, "Saga", 10, 11);
            db.Execute("INSERT INTO collection_progress (account_id, collection_id, item_id, seq, started_at, changed_at) VALUES (?1, ?2, ?3, 0, 1, 1)",
                Admin, B.Id(600), B.Id(10));
        });
        var routes = B.Navigated(signedIn);
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(new CollectionRoute(B.Id(600))));

        Assert.Equal(
            [
                ["Play", "Mark as Watched", "Favorite"],
                ["Start over", "Skip to next", "Clear progress"],
                ["Add to playlist", "Add to station"],
            ],
            Titles(menu));
        Assert.Equal(new AddTarget(PlaylistKind.Movies, CollectionId: B.Id(600)), menu!.Adds);
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.Play)));
        Assert.Equal([new PlayerRoute(new PlayRequest(B.Id(10)) { CollectionId = B.Id(600) })], routes);

        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.SkipToNext)));
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.Favorite)));
        var skip = Queued(signedIn.Sync.Replica.Folder)[0];
        Assert.Equal("putCollectionProgress", skip.Operation);
        var body = JsonDocument.Parse(skip.Body!).RootElement;
        Assert.True(body.GetProperty("skip").GetBoolean());
        Assert.Equal(B.Id(10), body.GetProperty("itemId").GetGuid());
        var moved = await ItemMenu.ReadAsync(signedIn, Tile(new CollectionRoute(B.Id(600))));
        Assert.Equal(["Play", "Mark as Watched", "Unfavorite"], Titles(moved)[0]);
        Assert.Equal(B.Id(11), (await signedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT item_id FROM collection_progress", r => ReplicaRows.Id(r, "item_id")))).Single());
    }

    [Fact]
    public async Task AnAlbumTileGoesToItsArtistAndStarsAsAnyTitleDoes()
    {
        var signedIn = Seeded(_ => { });
        var routes = B.Navigated(signedIn);
        var menu = await ItemMenu.ReadAsync(signedIn, MusicCards.Album(new MusicAlbum { Id = MusicRig.Id(1), Title = "In Rainbows" }));

        Assert.Equal([["Play", "Favorite"], ["Go to artist", "Add to playlist", "Add to station"]], Titles(menu));
        Assert.Equal(new AddTarget(PlaylistKind.Music, MusicRig.Id(1)), menu!.Adds);
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.GoToArtist)));
        Assert.Equal([new ArtistRoute(MusicRig.Id(500))], routes);
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.Favorite)));
        var star = Assert.Single(Sent(signedIn));
        Assert.Equal("putFavorite", star.Operation);
        Assert.StartsWith($"/profiles/{Admin}/favorites/{MusicRig.Id(1)}?", star.Path, StringComparison.Ordinal);
        Assert.Equal(["Play", "Unfavorite"], Titles(await ItemMenu.ReadAsync(signedIn, new AlbumRoute(MusicRig.Id(1))))[0]);
    }

    [Fact]
    public async Task ASongRowOnItsAlbumGoesOnlyToItsArtistAndPlaysFromItsRow()
    {
        var server = new FakeServer();
        server.On("POST", "/playback/sessions", s =>
            FakeServer.Answer(201, MusicPlayerTests.Stream(MusicPlayerTests.Session(s.Json.GetProperty("itemId").GetGuid()), s.Json.GetProperty("positionMs").GetInt64())));
        server.On("PUT", "/playback/sessions/{id}/position", _ => FakeServer.Answer(204));
        server.On("DELETE", "/playback/sessions/{id}", _ => FakeServer.Answer(204));
        var signedIn = Seeded(_ => { }, server: server);
        var player = new MusicPlayer(signedIn, new FakeAudio(), _ => Task.FromResult(new CapabilitySnapshot()));
        var album = new AlbumViewModel(signedIn, new AlbumRoute(MusicRig.Id(1)), player);
        await album.AppearAsync();
        var menu = await ItemMenu.ReadAsync(signedIn, album.Tracks[1], album);

        Assert.Equal([["Play", "Favorite"], ["Go to artist", "Add to playlist", "Add to station"]], Titles(menu));
        Assert.Equal(new AddTarget(PlaylistKind.Music, MusicRig.Id(12)), menu!.Adds);
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.Play)));
        Assert.Equal([MusicRig.Id(12)], server.Sent("POST", "/playback/sessions").Select(s => s.Json.GetProperty("itemId").GetGuid()));
        Assert.Equal(3, player.Queue.Entries.Count);
    }

    [Fact]
    public async Task AVideoTileGoesToItsChannelAndForMarksTheChannel()
    {
        var signedIn = Seeded(_ => { });
        var routes = B.Navigated(signedIn);
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(new VideoRoute(MusicRig.Id(71))));

        Assert.Equal(
            [
                ["Play", "Mark as Watched", "Favorite"],
                ["Go to channel", "Add to playlist", "Add to station"],
                ["For: Everyone"],
            ],
            Titles(menu));
        Assert.Equal(ForChoice.Channels, Entry(menu!, MenuAction.For).Choices.ToArray());
        Assert.Null(await menu!.ChooseAsync(ForChoice.Channels[2]));
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.GoToChannel)));
        Assert.Equal([new ChannelRoute(MusicRig.Id(601))], routes);
        Assert.Equal([("setAudience", $"/items/{MusicRig.Id(601)}/audience")], Sent(signedIn));
        Assert.Equal(["For: Kids"], Titles(await ItemMenu.ReadAsync(signedIn, new ChannelRoute(MusicRig.Id(601)), tile: false))[^1]);
    }

    [Fact]
    public async Task AChannelTileMarksEveryVideoAndPlaysItsNewest()
    {
        var signedIn = Seeded(_ => { });
        var routes = B.Navigated(signedIn);
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(new ChannelRoute(MusicRig.Id(601))));

        Assert.Equal([["Play", "Mark as Watched", "Favorite"], ["Add to playlist", "Add to station"], ["For: Everyone"]], Titles(menu));
        Assert.Null(await menu!.RunAsync(Entry(menu, MenuAction.Play)));
        Assert.Equal([new PlayerRoute(new PlayRequest(MusicRig.Id(71)))], routes);
        Assert.Null(await menu.RunAsync(Entry(menu, MenuAction.MarkWatched)));
        Assert.Equal(["putYouTubeChannelWatchState"], Sent(signedIn).Select(a => a.Operation));
    }

    [Fact]
    public async Task APageMoreHasNoTileSectionAndAPersonOrStationNoMenu()
    {
        var signedIn = Seeded(db => R.Movie(db, 10, "Lantern", 2001));

        Assert.Equal([["Watch Together"], ["Add to playlist", "Add to station"], ["For: Adults"]],
            Titles(await ItemMenu.ReadAsync(signedIn, new ItemRoute(B.Id(10)), tile: false, watchTogether: true)));
        Assert.Null(await ItemMenu.ReadAsync(signedIn, Tile(new PersonRoute(B.Id(10)))));
        Assert.Null(await ItemMenu.ReadAsync(signedIn, Tile(new StationPlayerRoute(B.Id(10)))));
        Assert.Null(await ItemMenu.ReadAsync(signedIn, Tile(new ItemRoute(B.Id(99)))));
    }
}
