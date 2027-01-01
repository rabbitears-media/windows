using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Browse;

public class OtherScreensTests
{
    private static FakeServer Base() => new FakeServer()
        .Json("GET", "/profiles/{id}/watch-state", B.Page([]))
        .Json("GET", "/profiles/{id}/show-progress", B.Page([]));

    // Person.

    /// <summary>A signed-in profile whose replica holds only the catalog seed writes.</summary>
    private static SignedIn Seeded(Action<Microsoft.Data.Sqlite.SqliteConnection> seed, bool kid = false, FakeServer? server = null)
    {
        var signedIn = R.SignIn(server, kid: kid);
        R.Write(signedIn, db =>
        {
            R.Clear(db);
            seed(db);
        }).Wait();
        return signedIn;
    }

    [Fact]
    public async Task APersonShowsTheirNameAndEveryTitleTheProfileBrowsesCreditingThemByTitle()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            R.Show(db, 20, "Alpha");
            R.Movie(db, 11, "Bravo", audience: "kids");
            for (var i = 0; i < 70; i++) R.Movie(db, 100 + i, $"Zed {i:00}");
            R.Person(db, 80, "Ada Lovelace", "/artwork/people/a.jpg", [10, 20, 11, .. Enumerable.Range(100, 70)]);
        }, kid: true);
        var person = new PersonViewModel(signedIn, new PersonRoute(B.Id(80)));
        await person.AppearAsync();

        Assert.Equal("Ada Lovelace", person.Name);
        Assert.Equal("/artwork/people/a.jpg", person.Headshot);
        // The kid opens no adults' title.
        Assert.Equal(["Bravo"], person.Items.Select(c => c.Title));
        Assert.False(person.HasMore);

        var admin = new PersonViewModel(Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            R.Show(db, 20, "Alpha");
            for (var i = 0; i < 70; i++) R.Movie(db, 100 + i, $"Zed {i:00}");
            R.Person(db, 80, "Ada Lovelace", null, [10, 20, .. Enumerable.Range(100, 70)]);
        }), new PersonRoute(B.Id(80)));
        await admin.AppearAsync();
        Assert.Equal(["Alpha", "Lantern", "Zed 00"], admin.Items.Take(3).Select(c => c.Title));
        Assert.Equal(72, admin.Items.Count);
        Assert.False(admin.HasMore);
    }

    [Fact]
    public async Task APersonTheProfileDoesNotMeetIsNotAvailable()
    {
        var person = new PersonViewModel(Seeded(db => R.Person(db, 80, "Stranger", null)), new PersonRoute(B.Id(81)));
        await person.AppearAsync();
        Assert.Equal("Not available.", person.Error);
    }

    // Collections.

    [Fact]
    public async Task CollectionsListByNameWithTheMoviesTheProfileBrowses()
    {
        var signedIn = Seeded(db =>
        {
            foreach (var n in new[] { 10, 11, 12, 13 }) R.Movie(db, n, $"Movie {n}", audience: n == 13 ? "adults" : "kids", rating: "G");
            R.Collection(db, 600, "Saga", 10, 11, 12);
            R.Collection(db, 601, "Duo", 12, 13);
            R.Collection(db, 602, "Grown", 13, 13 + 1);
            R.State(db, 10, watched: true, profile: Kid);
        }, kid: true);
        var collections = new CollectionsViewModel(signedIn, new CollectionsRoute());
        await collections.AppearAsync();

        // A kid sees one only while it browses a movie of it, and counts what it browses.
        Assert.Equal([("Duo", "1 movie"), ("Saga", "3 movies")], collections.Items.Select(c => (c.Title, c.Subtitle!)));
        Assert.Equal(new CollectionRoute(B.Id(601)), collections.Items[0].Route);
        Assert.Equal(Core.Format.WatchSteps.Container(3, 1, false), collections.Items[1].WatchStep);
        Assert.False(collections.HasMore);
    }

    [Fact]
    public async Task AWatchChangeReadsTheCollectionsAgainAtMostOnceAMinute()
    {
        var time = new ManualTime();
        var signedIn = R.SignIn(time: time);
        await R.Write(signedIn, db =>
        {
            R.Clear(db);
            R.Movie(db, 10, "One");
            R.Movie(db, 11, "Two");
            R.Collection(db, 600, "Saga", 10, 11);
        });
        var collections = new CollectionsViewModel(signedIn, new CollectionsRoute());
        await collections.AppearAsync();
        Assert.Equal(Core.Format.WatchSteps.Unwatched, collections.Items.Single().WatchStep);

        await R.Write(signedIn, db => R.State(db, 10, watched: true), ("watch_state", [Admin, B.Id(10)]));
        await B.Until(() => time.HasTimerAt(WatchPacer.Pace));
        Assert.Equal(Core.Format.WatchSteps.Unwatched, collections.Items.Single().WatchStep);
        time.Advance(WatchPacer.Pace);
        await B.Until(() => collections.Items.Single().WatchStep == Core.Format.WatchSteps.Container(2, 1, false));

        await R.Write(signedIn, db => R.Collection(db, 601, "Duo", 10, 11), ("collection", [B.Id(601)]));
        await B.Until(() => collections.Items.Count == 2);
    }

    // One collection.

    private static (FakeServer, CollectionViewModel, List<Route>) Saga(string? progress, string? state = null)
    {
        var server = Base()
            .Json("GET", $"/collections/{B.Id(600)}", $$"""{"id":"{{B.Id(600)}}","name":"Saga","movieCount":3,"unwatchedCount":2,"watchStep":30,"overview":"A saga."}""")
            .Json("GET", $"/collections/{B.Id(600)}/movies", B.Page([B.Movie(10, "One"), B.Movie(11, "Two"), B.Movie(12, "Three", extra: """ "unavailable":true """)]))
            .Json("GET", $"/items/{B.Id(11)}", B.Movie(11, "Two"))
            .Json("PUT", $"/profiles/{{id}}/collections/{B.Id(600)}/progress", "{}")
            .Json("DELETE", $"/profiles/{{id}}/collections/{B.Id(600)}/progress", "", 204)
            .Json("PUT", "/profiles/{id}/watch-state/batch", "", 204);
        if (progress is not null) server.Json("GET", $"/profiles/{{id}}/collections/{B.Id(600)}/progress", progress);
        if (state is not null) server.Json("GET", $"/profiles/{{id}}/watch-state/{B.Id(11)}", state);
        var signedIn = B.SignIn(server);
        return (server, new CollectionViewModel(signedIn, new CollectionRoute(B.Id(600))), B.Navigated(signedIn));
    }

    private static string Progress(string status, int index = 1) =>
        $$"""{"collectionId":"{{B.Id(600)}}","status":"{{status}}","index":{{index}},"count":3,"itemId":"{{B.Id(11)}}"}""";

    [Fact]
    public async Task ACollectionResumesWhereTheProfileIsAndSaysHow()
    {
        var (_, collection, routes) = Saga(Progress("resuming"), B.State(11, positionMs: 600_000, edition: 5));
        await collection.AppearAsync();

        Assert.Equal(B.Id(600), collection.CollectionId);
        Assert.Equal("Saga", collection.Name);
        Assert.Equal("3 movies · 2 unwatched", collection.Line);
        Assert.Equal(["One", "Two", "Three"], collection.Items.Select(c => c.Title));
        Assert.Equal("Resume", collection.PlayLabel);
        Assert.Equal("2 of 3 · Two", collection.PlayLine);
        Assert.Equal(B.Id(11).ToString(), collection.CurrentKey);
        Assert.True(collection.HasProgress);
        Assert.Equal(B.Id(11), collection.PlayItemId);
        collection.PlayCommand.Execute(null);
        var request = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal((B.Id(11), (Guid?)B.Id(600), (Guid?)B.Id(5)), (request.ItemId, request.CollectionId, request.EditionId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("complete")]
    public async Task WithNoPlaceOrAFinishedRunPlayStartsTheFirstMovie(string? status)
    {
        var (_, collection, routes) = Saga(status is null ? null : Progress(status));
        await collection.AppearAsync();
        Assert.Equal("Play", collection.PlayLabel);
        Assert.Equal("", collection.PlayLine);
        Assert.Null(collection.CurrentKey);
        Assert.False(collection.HasProgress);
        Assert.Equal(B.Id(10), collection.PlayItemId);
        collection.PlayCommand.Execute(null);
        Assert.Equal(B.Id(10), Assert.IsType<PlayerRoute>(routes[^1]).Request.ItemId);
    }

    [Fact]
    public async Task ProgressActionsWriteTheMoveAndReload()
    {
        var (server, collection, _) = Saga(Progress("next"));
        await collection.AppearAsync();

        await collection.SkipToNextCommand.ExecuteAsync(null);
        var skip = server.Sent("PUT", $"/profiles/{B.Profile}/collections/{B.Id(600)}/progress")[0].Json;
        Assert.True(skip.GetProperty("skip").GetBoolean());
        Assert.Equal((1, B.Id(11).ToString()), (skip.GetProperty("index").GetInt32(), skip.GetProperty("itemId").GetString()));

        await collection.StartOverProgressCommand.ExecuteAsync(null);
        var restart = server.Sent("PUT", $"/profiles/{B.Profile}/collections/{B.Id(600)}/progress")[1].Json;
        Assert.True(restart.GetProperty("restart").GetBoolean());
        Assert.Equal((0, B.Id(10).ToString()), (restart.GetProperty("index").GetInt32(), restart.GetProperty("itemId").GetString()));

        await collection.ClearProgressCommand.ExecuteAsync(null);
        Assert.Single(server.Sent("DELETE", $"/profiles/{B.Profile}/collections/{B.Id(600)}/progress"));
    }

    [Fact]
    public async Task WatchedAndShuffleActOnTheCollection()
    {
        var (server, collection, routes) = Saga(null);
        await collection.AppearAsync();
        await collection.ToggleWatchedCommand.ExecuteAsync(null);
        Assert.Equal(B.Id(600).ToString(), server.Sent("PUT", $"/profiles/{B.Profile}/watch-state/batch").Single().Json.GetProperty("itemIds")[0].GetString());

        await collection.ShuffleCommand.ExecuteAsync(null);
        var request = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal([B.Id(10), B.Id(11)], request.Queue!.Append(request.ItemId).Order());
        Assert.Equal(0, request.PositionMs);
    }

    // Occasions.

    [Fact]
    public async Task AnActiveOccasionListsItsMembersAndTheColorsItDrawsBehindThem()
    {
        var server = Base()
            .Json("GET", $"/occasions/{B.Id(500)}", $$"""{"id":"{{B.Id(500)}}","name":"Halloween","active":true,"colors":["#111111","#222222","#333333"],"wash":{"strength":200,"brightness":10,"sharpness":30,"reach":100} }""")
            .Json("GET", "/items", B.Page([B.Movie(10, "Pumpkin")]));
        var occasion = new OccasionViewModel(B.SignIn(server), new OccasionRoute(B.Id(500)));
        await occasion.AppearAsync();
        Assert.Equal("Halloween", occasion.Name);
        Assert.Equal(["#111111", "#222222", "#333333"], occasion.Look!.Colors);
        Assert.Equal((200, 10, 30, 100), (occasion.Look.Strength, occasion.Look.Brightness, occasion.Look.Sharpness, occasion.Look.Reach));
        Assert.Equal(["Pumpkin"], occasion.Items.Select(c => c.Title));
        Assert.Equal(B.Id(500).ToString(), B.Query(server.Requests.Last(r => r.Path == "/items"), "occasionId"));
    }

    [Fact]
    public async Task AnOccasionOutOfSeasonOrWithoutThreeColorsIsNotFoundOrPlain()
    {
        var gone = new FakeServer().Json("GET", $"/occasions/{B.Id(500)}", $$"""{"id":"{{B.Id(500)}}","name":"Old","active":false}""");
        var off = new OccasionViewModel(B.SignIn(gone), new OccasionRoute(B.Id(500)));
        await off.AppearAsync();
        Assert.Equal("This occasion isn’t in season.", off.Error);

        var plain = Base().Json("GET", $"/occasions/{B.Id(500)}", $$"""{"id":"{{B.Id(500)}}","name":"Plain","active":true,"colors":["#111111"],"wash":{"strength":200} }""")
            .Json("GET", "/items", B.Page([]));
        var occasion = new OccasionViewModel(B.SignIn(plain), new OccasionRoute(B.Id(500)));
        await occasion.AppearAsync();
        Assert.Null(occasion.Look);
    }

    // Favorites.

    [Fact]
    public async Task FavoritesGroupByKindAndLeaveOutWhatIsGoneAndWhatNothingOpens()
    {
        var server = Base()
            .Json("GET", "/profiles/{id}/favorites", B.Page([
                $$"""{"itemId":"{{B.Id(10)}}","kind":"movie"}""", $$"""{"itemId":"{{B.Id(11)}}","kind":"movie"}""",
                $$"""{"itemId":"{{B.Id(600)}}","kind":"collection"}""", $$"""{"itemId":"{{B.Id(70)}}","kind":"song"}""", $$"""{"itemId":"{{B.Id(71)}}","kind":"hologram"}"""]))
            .Json("GET", $"/items/{B.Id(10)}", B.Movie(10, "Lantern"))
            .Json("GET", $"/collections/{B.Id(600)}", $$"""{"id":"{{B.Id(600)}}","name":"Saga","movieCount":3}""");
        var favorites = new FavoritesViewModel(B.SignIn(server), new FavoritesRoute());
        await favorites.AppearAsync();

        Assert.Null(favorites.Error);
        Assert.Equal([("Movies", "Lantern"), ("Collections", "Saga")], favorites.Sections.Select(s => (s.Title, s.Cards.Single().Title)));
    }

    [Fact]
    public async Task AFavoritePlaylistShowsItsOwnersImageBeforeItsPoster()
    {
        var server = Base()
            .Json("GET", "/profiles/{id}/favorites", B.Page([$$"""{"itemId":"{{B.Id(700)}}","kind":"playlist"}"""]))
            .Json("GET", "/profiles/{id}/playlists/{id}", $$"""{"id":"{{B.Id(700)}}","name":"Mix","kind":"movies","itemCount":2,"posterUrl":"/p","imageUrl":"/i?v=1"}""");
        var favorites = new FavoritesViewModel(B.SignIn(server), new FavoritesRoute());
        await favorites.AppearAsync();
        Assert.Equal("/i?v=1", favorites.Sections.Single().Cards.Single().Artwork);
    }

    [Fact]
    public async Task AFavoritePlaylistIsDrawnAsItsPlaylistTileIs()
    {
        var server = Base()
            .Json("GET", "/profiles/{id}/favorites", B.Page([$$"""{"itemId":"{{B.Id(700)}}","kind":"playlist"}""", $$"""{"itemId":"{{B.Id(701)}}","kind":"playlist"}"""]))
            .On("GET", "/profiles/{id}/playlists/{id}", sent => FakeServer.Answer(200, sent.Path.Contains(B.Id(700).ToString())
                ? $$"""{"id":"{{B.Id(700)}}","name":"Mix","kind":"music","itemCount":2,"durationMs":360000,"shared":true,"ownerName":"Ann"}"""
                : $$"""{"id":"{{B.Id(701)}}","name":"Clips","kind":"youtube","itemCount":1,"durationMs":60000}"""));
        var favorites = new FavoritesViewModel(B.SignIn(server), new FavoritesRoute());
        await favorites.AppearAsync();
        var mix = new Playlist { Id = B.Id(700), Name = "Mix", Kind = PlaylistKind.Music, ItemCount = 2, DurationMs = 360000, Shared = true, OwnerName = "Ann" };
        var clips = new Playlist { Id = B.Id(701), Name = "Clips", Kind = PlaylistKind.Youtube, ItemCount = 1, DurationMs = 60000 };
        var cards = favorites.Sections.Single().Cards;
        Assert.Equal([PlaylistTile.Of(mix)!.Card, PlaylistTile.Of(clips)!.Card], cards);
        Assert.Equal([(CardShape.Square, true), (CardShape.Landscape, false)], cards.Select(c => (c.Shape, c.Subtitle!.Contains("Shared by Ann"))));
    }

    // Search.

    private static (FakeServer, SearchViewModel) Search(string? query = null)
    {
        var server = Base().On("GET", "/search", sent => FakeServer.Answer(200, B.Query(sent, "q") switch
        {
            "dune" => $$"""
                {"movies":[{{B.Movie(10, "Dune")}}],"shows":[{{B.Show(20, "Dune: Prophecy")}}],"episodes":[{{B.Episode(41, 21, 20, 1, "Dune ep")}}],
                 "people":[{"id":"{{B.Id(80)}}","name":"Dune Person"}],
                 "songs":[{"id":"{{B.Id(70)}}","title":"Song","albumId":"{{B.Id(72)}}","artistName":"Art"}],
                 "albums":[{"id":"{{B.Id(72)}}","title":"Album","artistName":"Art","year":1999}],
                 "artists":[{"id":"{{B.Id(73)}}","name":"Artist"}],
                 "channels":[{"id":"{{B.Id(74)}}","title":"Chan","videoCount":2}],
                 "videos":[{"id":"{{B.Id(75)}}","title":"Vid","channelTitle":"Chan"}]}
                """,
            _ => "{}",
        }));
        return (server, new SearchViewModel(B.SignIn(server), new SearchRoute(query)));
    }

    [Fact]
    public async Task SearchSectionsFollowAppleOrderAndOpenTheRightScreens()
    {
        var (server, search) = Search("dune");
        await search.AppearAsync();

        Assert.Equal(["Movies", "TV", "Songs", "Albums", "Artists", "Videos", "Channels", "People"], search.Sections.Select(s => s.Title));
        Assert.Equal(["Dune: Prophecy", "Dune ep"], search.Sections[1].Cards.Select(c => c.Title));
        Assert.Equal(new AlbumRoute(B.Id(72)), search.Sections[2].Cards[0].Route);
        Assert.Equal(new AddTarget(PlaylistKind.Music, B.Id(70)), search.Sections[2].Cards[0].Add);
        Assert.Equal(new ArtistRoute(B.Id(73)), search.Sections[4].Cards[0].Route);
        Assert.IsType<VideoRoute>(search.Sections[5].Cards[0].Route);
        Assert.Equal(new ChannelRoute(B.Id(74)), search.Sections[6].Cards[0].Route);
        Assert.Equal(new PersonRoute(B.Id(80)), search.Sections[7].Cards[0].Route);
        Assert.Null(search.NoResultsText);
        Assert.Single(server.Sent("GET", "/search"));
    }

    [Fact]
    public async Task TypingWaitsForAPauseAndAsksOnceForTheLastText()
    {
        var (server, search) = Search();
        await search.AppearAsync();
        Assert.Empty(server.Sent("GET", "/search"));

        search.Query = "du";
        await Task.Delay(100, TestContext.Current.CancellationToken);
        search.Query = "dune";
        await B.Until(() => search.Sections.Count > 0);

        var asked = server.Sent("GET", "/search");
        Assert.Equal("dune", B.Query(asked.Single(), "q"));
    }

    [Fact]
    public async Task AnAnswerToOlderTextIsDroppedAndNothingFoundIsSaid()
    {
        var gate = new TaskCompletionSource();
        var server = Base().OnAsync("GET", "/search", async sent =>
        {
            if (B.Query(sent, "q") == "slow") await gate.Task;
            return FakeServer.Answer(200, B.Query(sent, "q") == "slow" ? $$"""{"movies":[{{B.Movie(10, "Slow")}}]}""" : "{}");
        });
        var search = new SearchViewModel(B.SignIn(server), new SearchRoute(null));
        await search.AppearAsync();

        search.Query = "slow";
        await B.Until(() => server.Sent("GET", "/search").Count == 1);
        search.Query = "fast";
        await B.Until(() => search.NoResultsText is not null);
        gate.SetResult();
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Equal("Nothing matches “fast”.", search.NoResultsText);
        Assert.Empty(search.Sections);
    }

    [Fact]
    public async Task BlankTextClearsTheResultsAndAsksNothing()
    {
        var (server, search) = Search("dune");
        await search.AppearAsync();
        Assert.NotEmpty(search.Sections);
        search.Query = "   ";
        await B.Until(() => search.Sections.Count == 0);
        Assert.Single(server.Sent("GET", "/search"));
        Assert.Null(search.NoResultsText);
    }

    // Wiring.

    [Fact]
    public void EveryBrowsingRouteHasItsScreen()
    {
        var signedIn = B.SignIn(new FakeServer());
        Assert.IsType<HomeViewModel>(Screens.Create(new HomeRoute(), signedIn));
        Assert.IsType<LibraryViewModel>(Screens.Create(new LibraryRoute(LibraryKind.Tv), signedIn));
        Assert.IsType<ItemViewModel>(Screens.Create(new ItemRoute(B.Id(1)), signedIn));
        Assert.IsType<PersonViewModel>(Screens.Create(new PersonRoute(B.Id(1)), signedIn));
        Assert.IsType<SearchViewModel>(Screens.Create(new SearchRoute("x"), signedIn));
        Assert.IsType<FavoritesViewModel>(Screens.Create(new FavoritesRoute(), signedIn));
        Assert.IsType<CollectionsViewModel>(Screens.Create(new CollectionsRoute(), signedIn));
        Assert.IsType<CollectionViewModel>(Screens.Create(new CollectionRoute(B.Id(1)), signedIn));
        Assert.IsType<OccasionViewModel>(Screens.Create(new OccasionRoute(B.Id(1)), signedIn));
    }
}
