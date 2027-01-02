using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Browse;

public class OtherScreensTests
{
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
        Assert.Equal("A", person.Initial);
        Assert.Equal(RabbitEars.Core.Session.SessionText.Color(null, B.Id(80)), person.Color);
        Assert.Equal("/artwork/people/a.jpg", person.Headshot);
        // The kid opens no adults' title.
        Assert.Equal(["Bravo"], person.Items.Select(c => c.Title));
        Assert.Equal("1 title", person.CountText);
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
        Assert.Equal("72 titles", admin.CountText);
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

    /// <summary>Saga of One, Two and Three (whose file is missing), in release order, with the server answering its place as place says.</summary>
    private static (SignedIn, CollectionViewModel, List<Route>) Saga(FakeServer server, Action<Microsoft.Data.Sqlite.SqliteConnection>? more = null, TimeProvider? time = null, params string[] features)
    {
        var signedIn = R.SignIn(server, time: time, features: features);
        R.Write(signedIn, db =>
        {
            R.Clear(db);
            R.Movie(db, 12, "Three", 2003);
            R.Movie(db, 10, "One", 2001);
            R.Movie(db, 11, "Two", 2002);
            db.Execute("INSERT INTO edition (id, item_id) VALUES (?1, ?2)", B.Id(13), B.Id(12));
            db.Execute("INSERT INTO media_file (id, missing_at) VALUES (?1, 1)", B.Id(14));
            db.Execute("INSERT INTO edition_file VALUES (?1, ?2)", B.Id(13), B.Id(14));
            R.Collection(db, 600, "Saga", 10, 11, 12);
            more?.Invoke(db);
        }).Wait();
        return (signedIn, new CollectionViewModel(signedIn, new CollectionRoute(B.Id(600))), B.Navigated(signedIn));
    }

    private static FakeServer Placed(string? status, int index = 1) =>
        status is null ? new FakeServer() : new FakeServer().Json("GET", $"/profiles/{{id}}/collections/{B.Id(600)}/progress",
            $$"""{"collectionId":"{{B.Id(600)}}","status":"{{status}}","index":{{index}},"count":3,"itemId":"{{B.Id(11)}}"}""");

    [Fact]
    public async Task ACollectionResumesWhereTheServerPlacesTheProfileAndSaysHow()
    {
        var (_, collection, routes) = Saga(Placed("resuming"), db =>
        {
            R.State(db, 10, watched: true);
            R.State(db, 11, positionMs: 600_000, edition: B.Id(5));
        });
        await collection.AppearAsync();

        Assert.Equal(B.Id(600), collection.CollectionId);
        Assert.Equal(("Saga", "About Saga."), (collection.Name, collection.Overview));
        Assert.Equal("3 movies · 2 unwatched", collection.Line);
        Assert.Equal(["One", "Two", "Three"], collection.Items.Select(c => c.Title));
        Assert.Equal(Core.Format.WatchSteps.Watched, collection.Items[0].WatchStep);
        Assert.Equal("Resume", collection.PlayLabel);
        Assert.Equal("2 of 3 · Two", collection.PlayLine);
        Assert.Equal(("3 movies", "Resume", "2 of 3 · Two", true), (collection.Summary, collection.StartLabel, collection.Span, collection.OffersShuffle));
        Assert.Equal(B.Id(11).ToString(), collection.CurrentKey);
        Assert.True(collection.HasProgress);
        Assert.Equal(B.Id(11), collection.PlayItemId);
        collection.PlayCommand.Execute(null);
        var request = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal((B.Id(11), (Guid?)B.Id(600), (Guid?)B.Id(5)), (request.ItemId, request.CollectionId, request.EditionId));
    }

    [Fact]
    public async Task EachRowIsNumberedMarksTheCurrentMovieAndPlaysTheCollectionFromItself()
    {
        var (_, collection, routes) = Saga(Placed("resuming"), db => R.State(db, 11, positionMs: 600_000, edition: B.Id(5)));
        await collection.AppearAsync();

        Assert.Equal([(1, "One", false), (2, "Two", true), (3, "Three", false)], collection.Rows.Select(r => (r.Number, r.Card.Title, r.Current)));
        // The current row resumes in its saved edition; another starts where its own place is.
        collection.PlayRowCommand.Execute(collection.Rows[2]);
        Assert.Empty(routes);
        collection.PlayRowCommand.Execute(collection.Rows[0]);
        var first = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal((B.Id(10), (Guid?)B.Id(600), (Guid?)null), (first.ItemId, first.CollectionId, first.EditionId));
        collection.PlayRowCommand.Execute(collection.Rows[1]);
        Assert.Equal((Guid?)B.Id(5), Assert.IsType<PlayerRoute>(routes[^1]).Request.EditionId);

        // A menu's Play on a row plays it there too.
        Assert.True(collection.Plays(collection.Rows[0].Card));
        Assert.False(collection.Plays(new Card("other", "Other", null, null, CardShape.Poster, 0, new ItemRoute(B.Id(10)))));
        collection.PlayChosen(collection.Rows[0].Card);
        Assert.Equal(B.Id(10), Assert.IsType<PlayerRoute>(routes[^1]).Request.ItemId);
        Assert.Equal(3, routes.Count);
    }

    [Fact]
    public async Task ARowPlaysOnlyWhileTheServerAnswers()
    {
        var server = Placed("resuming");
        var (signedIn, collection, routes) = Saga(server);
        await collection.AppearAsync();
        await server.ReachAsync(signedIn, false);
        collection.PlayRowCommand.Execute(collection.Rows[0]);
        Assert.Empty(routes);
        await server.ReachAsync(signedIn, true);
        collection.PlayRowCommand.Execute(collection.Rows[0]);
        Assert.Single(routes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("complete")]
    public async Task WithNoPlaceOrAFinishedRunPlayStartsTheFirstMovie(string? status)
    {
        // The replica's anchor counts only while the server cannot say.
        var (_, collection, routes) = Saga(Placed(status), db => db.Execute(
            $"INSERT INTO {ReplicaPeople.Stored("collection_progress")} VALUES (?1, ?2, ?3, 1, 1, 1)", Admin, B.Id(600), B.Id(11)));
        await collection.AppearAsync();
        Assert.Equal("Play", collection.PlayLabel);
        Assert.Equal("", collection.PlayLine);
        Assert.Equal(("Play", "1 of 3 · One"), (collection.StartLabel, collection.Span));
        Assert.Null(collection.CurrentKey);
        Assert.False(collection.HasProgress);
        Assert.Equal(B.Id(10), collection.PlayItemId);
        collection.PlayCommand.Execute(null);
        Assert.Equal(B.Id(10), Assert.IsType<PlayerRoute>(routes[^1]).Request.ItemId);
    }

    [Theory]
    [InlineData("none", "Start", 10)]
    [InlineData("one", "Continue", 11)]
    [InlineData("all", "Rewatch", 10)]
    [InlineData("run", "Continue", 11)]
    public async Task OnAServerWithRunsACollectionsButtonStartsContinuesOrRewatchesAndSendsItsCollection(string watched, string label, int plays)
    {
        var (_, collection, routes) = Saga(watched == "run" ? Placed("next") : new FakeServer(), db =>
        {
            if (watched is "one") R.State(db, 10, watched: true, lastPlayed: 1);
            if (watched is "all")
                foreach (var movie in new[] { 10, 11, 12 }) R.State(db, movie, watched: true, lastPlayed: movie);
            if (watched is "run") R.State(db, 10, watched: true, lastPlayed: 1);
            if (watched is "run")
                db.Execute($"INSERT INTO {ReplicaPeople.Stored("collection_progress")} VALUES (?1, ?2, ?3, 1, 1, 1)", Admin, B.Id(600), B.Id(11));
        }, null, "show-runs");
        await collection.AppearAsync();

        Assert.Equal((label, label, "Dismiss"), (collection.PlayLabel, collection.StartLabel, collection.ClearLabel));
        collection.PlayCommand.Execute(null);
        var request = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal((B.Id(plays), B.Id(600), null), (request.ItemId, request.CollectionId, request.ShowId));
    }

    [Fact]
    public async Task OnAServerWithoutRunsACollectionKeepsPlayResumeAndClearProgress()
    {
        var (_, collection, _) = Saga(Placed("next"));
        await collection.AppearAsync();

        Assert.Equal(("Play", "Resume", "Clear progress"), (collection.PlayLabel, collection.StartLabel, collection.ClearLabel));
    }

    [Fact]
    public async Task OfflineThePlaceIsTheReplicasAnchorFollowingItsMovie()
    {
        var server = new FakeServer().OnAsync("GET", $"/profiles/{{id}}/collections/{B.Id(600)}/progress", _ => throw new HttpRequestException("offline"));
        // The anchor's row no longer holds its movie, so the place follows the movie to its row.
        var (_, collection, _) = Saga(server, db =>
        {
            db.Execute($"INSERT INTO {ReplicaPeople.Stored("collection_progress")} VALUES (?1, ?2, ?3, 0, 1, 1)", Admin, B.Id(600), B.Id(11));
            R.State(db, 11, positionMs: 60_000);
        });
        await collection.AppearAsync();
        Assert.Null(collection.Error);
        Assert.Equal(("Resume", "2 of 3 · Two"), (collection.PlayLabel, collection.PlayLine));
    }

    [Fact]
    public async Task ACollectionTheProfileDoesNotBrowseIsNotAvailable()
    {
        var (_, collection, _) = Saga(new FakeServer(), db => db.Execute("DELETE FROM collection_movie WHERE item_id != ?1", B.Id(10)));
        await collection.AppearAsync();
        Assert.Equal("Not available.", collection.Error);
    }

    [Fact]
    public async Task ProgressMovesAreQueuedAndLandInTheReplica()
    {
        var (signedIn, collection, _) = Saga(Placed("next"), time: new ManualTime());
        await collection.AppearAsync();
        Task<(long Seq, Guid? Item)?> Anchor() => signedIn.Sync.Replica.ReadAsync(db => db.Rows(
            "SELECT seq, item_id FROM collection_progress WHERE account_id = ?1 AND collection_id = ?2",
            r => ((long, Guid?)?)(r.GetInt64(0), ReplicaRows.Id(r, "item_id")), Admin, B.Id(600)).SingleOrDefault());

        await collection.SkipToNextCommand.ExecuteAsync(null);
        Assert.Equal((2L, (Guid?)B.Id(12)), await Anchor());
        await collection.StartOverProgressCommand.ExecuteAsync(null);
        Assert.Equal((0L, (Guid?)B.Id(10)), await Anchor());
        await collection.ClearProgressCommand.ExecuteAsync(null);
        Assert.Null(await Anchor());

        var queued = Queued(signedIn.Sync.Replica.Folder);
        Assert.Equal(["putCollectionProgress", "putCollectionProgress", "deleteCollectionProgress"], queued.Select(q => q.Operation));
        Assert.All(queued, q => Assert.Equal($"/profiles/{Admin}/collections/{B.Id(600)}/progress", q.Path.Split('?')[0]));
        using var skip = System.Text.Json.JsonDocument.Parse(queued[0].Body!);
        Assert.True(skip.RootElement.GetProperty("skip").GetBoolean());
        Assert.Equal((1, B.Id(11)), (skip.RootElement.GetProperty("index").GetInt32(), skip.RootElement.GetProperty("itemId").GetGuid()));
        using var restart = System.Text.Json.JsonDocument.Parse(queued[1].Body!);
        Assert.True(restart.RootElement.GetProperty("restart").GetBoolean());
        Assert.Equal((0, B.Id(10)), (restart.RootElement.GetProperty("index").GetInt32(), restart.RootElement.GetProperty("itemId").GetGuid()));
    }

    [Fact]
    public async Task WatchedStarAndShuffleActOnTheMoviesTheProfileBrowses()
    {
        var (signedIn, collection, routes) = Saga(new FakeServer(), time: new ManualTime());
        await collection.AppearAsync();

        await collection.ToggleWatchedCommand.ExecuteAsync(null);
        await B.Until(() => collection.WatchStep == Core.Format.WatchSteps.Watched && collection.Items.All(c => c.WatchStep == Core.Format.WatchSteps.Watched));
        Assert.Equal("putWatchStates", Assert.Single(Queued(signedIn.Sync.Replica.Folder)).Operation);

        await collection.ToggleFavoriteCommand.ExecuteAsync(null);
        await B.Until(() => collection.IsFavorite);
        Assert.Equal("Unfavorite", collection.FavoriteLabel);

        collection.ShuffleCommand.Execute(null);
        var request = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal([B.Id(10), B.Id(11)], request.Queue!.Append(request.ItemId).Order());
        Assert.Equal(0, request.PositionMs);
    }

    // Occasions.

    /// <summary>Halloween, in season through October, holding movies; shown on the day at.</summary>
    private static (SignedIn, OccasionViewModel) Halloween(DateTimeOffset at, string colors, params int[] movies)
    {
        var signedIn = R.SignIn(time: new ManualTime(at));
        R.Write(signedIn, db =>
        {
            R.Clear(db);
            db.Execute($"""
                INSERT INTO occasion (id, name, month, day, days_before, days_after, color1, color2, color3, wash_strength, wash_brightness, wash_sharpness, wash_reach)
                VALUES (?1, 'Halloween', 10, 31, 30, 1, {colors}, 200, 10, 30, 100)
                """, B.Id(500));
            foreach (var n in movies)
            {
                R.Movie(db, n, $"Movie {n - 100:00}");
                db.Execute("INSERT INTO occasion_item VALUES (?1, ?2)", B.Id(500), B.Id(n));
            }
        }).Wait();
        return (signedIn, new OccasionViewModel(signedIn, new OccasionRoute(B.Id(500))));
    }

    private static readonly DateTimeOffset October = new(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AnOccasionInSeasonListsItsMembersByTitleAndTheColorsItDrawsBehindThem()
    {
        var (signedIn, occasion) = Halloween(October, "'#111111', '#222222', '#333333'", [.. Enumerable.Range(100, 61)]);
        await occasion.AppearAsync();
        Assert.Equal("Halloween", occasion.Name);
        Assert.Equal(["#111111", "#222222", "#333333"], occasion.Look!.Colors);
        Assert.Equal((200, 10, 30, 100), (occasion.Look.Strength, occasion.Look.Brightness, occasion.Look.Sharpness, occasion.Look.Reach));
        Assert.Equal(60, occasion.Items.Count);
        Assert.Equal("Movie 00", occasion.Items[0].Title);
        Assert.True(occasion.HasMore);
        await occasion.LoadMoreAsync();
        Assert.Equal("Movie 60", occasion.Items.Last().Title);
        Assert.False(occasion.HasMore);

        // A title added to it shows.
        await R.Write(signedIn, db =>
        {
            R.Movie(db, 99, "Apple");
            db.Execute("INSERT INTO occasion_item VALUES (?1, ?2)", B.Id(500), B.Id(99));
        }, ("occasion_item", [B.Id(500), B.Id(99)]));
        await B.Until(() => occasion.Items.Count > 0 && occasion.Items[0].Title == "Apple");
    }

    [Fact]
    public async Task AnOccasionOutOfSeasonOrWithoutThreeColorsIsNotFoundOrPlain()
    {
        var (_, off) = Halloween(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero), "'#111111', '#222222', '#333333'", 100);
        await off.AppearAsync();
        Assert.Equal("This occasion isn’t in season.", off.Error);

        var (_, empty) = Halloween(October, "'#111111', '#222222', '#333333'");
        await empty.AppearAsync();
        Assert.Equal("This occasion isn’t in season.", empty.Error);

        var (_, plain) = Halloween(October, "'#111111', NULL, NULL", 100);
        await plain.AppearAsync();
        Assert.Null(plain.Error);
        Assert.Null(plain.Look);
    }

    // Favorites.

    [Fact]
    public async Task FavoritesGroupByKindNewestFirstAndLeaveOutWhatIsGoneAndWhatNothingOpens()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            R.Movie(db, 12, "Bravo");
            R.Movie(db, 13, "Alpha");
            R.Collection(db, 600, "Saga", 12, 13);
            db.Execute("INSERT INTO item (id, library_id, kind, parsed_title) VALUES (?1, ?3, 'song', 'Song'), (?2, ?3, 'hologram', 'Holo')", B.Id(70), B.Id(71), R.Movies);
            R.Favorite(db, 10, at: 1);
            R.Favorite(db, 12, at: 2);
            // Gone from the catalog.
            R.Favorite(db, 11, at: 3);
            R.Favorite(db, 70, at: 4);
            R.Favorite(db, 71, at: 5);
            R.Favorite(db, 600, table: "favorite_collection");
            // Not in the replica.
            R.Favorite(db, 700, table: "favorite_playlist");
        });
        var favorites = new FavoritesViewModel(signedIn, new FavoritesRoute());
        await favorites.AppearAsync();

        Assert.Null(favorites.Error);
        Assert.Equal([("Movies", new[] { "Bravo", "Lantern" }), ("Collections", ["Saga"])], favorites.Sections.Select(s => (s.Title, s.Cards.Select(c => c.Title).ToArray())));

        // A watch change on a movie of a starred collection marks it.
        await R.Write(signedIn, db => R.State(db, 13, watched: true), ("watch_state", [Admin, B.Id(13)]));
        await B.Until(() => favorites.Sections[1].Cards.Single().WatchStep == Core.Format.WatchSteps.Container(2, 1, false));

        await R.Write(signedIn, db => R.Favorite(db, 13, at: 6), ("favorite", [Admin, B.Id(13)]));
        await B.Until(() => favorites.Sections[0].Cards.Select(c => c.Title).SequenceEqual(["Alpha", "Bravo", "Lantern"]));
    }

    [Fact]
    public async Task FavoriteAlbumsArtistsAndChannelsComeFromTheReplicaWithTheServerGone()
    {
        var server = new FakeServer()
            .OnAsync("GET", "/music/albums/{id}", _ => throw new HttpRequestException("offline"))
            .OnAsync("GET", "/music/artists/{id}", _ => throw new HttpRequestException("offline"))
            .OnAsync("GET", "/youtube/channels/{id}", _ => throw new HttpRequestException("offline"));
        var favorites = new FavoritesViewModel(Seeded(db =>
        {
            Music.MusicKit.Seed(db);
            foreach (var (item, at) in new[] { (1, 1L), (4, 2L), (500, 3L), (601, 4L) })
                db.Execute("INSERT INTO favorite (account_id, item_id, created_at) VALUES (?1, ?2, ?3)", Admin, M(item), at);
        }, server: server), new FavoritesRoute());
        await favorites.AppearAsync();

        Assert.Equal([("Albums", new[] { "Homogenic", "In Rainbows" }), ("Artists", ["Radiohead"]), ("Channels", ["Veritasium"])],
            favorites.Sections.Select(s => (s.Title, s.Cards.Select(c => c.Title).ToArray())));
        Assert.Equal([new AlbumRoute(M(4)), new AlbumRoute(M(1))], favorites.Sections[0].Cards.Select(c => c.Route));
        Assert.Equal(("Björk", CardShape.Square), (favorites.Sections[0].Cards[0].Subtitle, favorites.Sections[0].Cards[0].Shape));
        Assert.Equal((new ArtistRoute(M(500)), CardShape.Circle), (favorites.Sections[1].Cards[0].Route, favorites.Sections[1].Cards[0].Shape));
        Assert.Equal((new ChannelRoute(M(601)), "4 videos"), (favorites.Sections[2].Cards[0].Route, favorites.Sections[2].Cards[0].Subtitle));
        Assert.DoesNotContain(server.Requests, r => r.Path.Contains("/music/") || r.Path.Contains("/youtube/"));
    }

    [Fact]
    public async Task AFavoritePlaylistShowsItsOwnersImageBeforeItsPoster()
    {
        Guid list = default, cover = Guid.CreateVersion7();
        var favorites = new FavoritesViewModel(Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            list = Playlists.PlaylistFixtures.SeedList(db, "Mix", items: B.Id(10));
            db.Execute("INSERT INTO cover (id, playlist_id, created_at) VALUES (?1, ?2, 1)", cover, list);
            db.Execute("INSERT INTO favorite_playlist (account_id, playlist_id, created_at) VALUES (?1, ?2, 1)", Admin, list);
        }), new FavoritesRoute());
        await favorites.AppearAsync();
        Assert.Equal($"/api/v2/profiles/{Admin}/playlists/{list}/image?v={cover}", favorites.Sections.Single().Cards.Single().Artwork);
    }

    [Fact]
    public async Task AFavoritePlaylistIsDrawnAsItsPlaylistTileIs()
    {
        Guid mix = default, clips = default;
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            mix = Playlists.PlaylistFixtures.SeedList(db, "Mix", "music");
            clips = Playlists.PlaylistFixtures.SeedList(db, "Clips", "youtube");
            db.Execute("INSERT INTO favorite_playlist (account_id, playlist_id, created_at) VALUES (?1, ?2, 2), (?1, ?3, 1)", Admin, mix, clips);
        });
        var favorites = new FavoritesViewModel(signedIn, new FavoritesRoute());
        await favorites.AppearAsync();
        var tiles = await signedIn.Sync.Replica.ReadAsync(db => new[] { mix, clips }.Select(id => PlaylistTile.Of(PlaylistRows.One(db, Admin, id)!)!.Card).ToList());
        var cards = favorites.Sections.Single().Cards;
        Assert.Equal(tiles, cards);
        Assert.Equal([CardShape.Square, CardShape.Landscape], cards.Select(c => c.Shape));
    }

    // Search.

    private static Guid M(int n) => Music.MusicRig.Id(n);

    /// <summary>A search over Dune's titles, music, videos and person in the replica.</summary>
    private static (FakeServer, SignedIn, SearchViewModel) Search(string? query = null, FakeServer? server = null)
    {
        server ??= new FakeServer();
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Dune");
            R.Show(db, 20, "Dune: Prophecy");
            R.Season(db, 21, 20, 1, 41);
            db.Execute("UPDATE shown_metadata SET title = 'Dune ep' WHERE item_id = ?1", B.Id(41));
            R.Person(db, 80, "Dune Person", null);
            db.Execute("INSERT INTO library (id, name, kind) VALUES (?1, 'Music', 'music'), (?2, 'YouTube', 'youtube')", M(900), M(910));
            Music.MusicKit.Item(db, 73, "artist", "Dune Artist");
            Music.MusicKit.Item(db, 72, "album", "Dune Album", 73, year: 1999);
            Music.MusicKit.Song(db, 70, "Dune Song", 72);
            Music.MusicKit.Song(db, 71, "Ads Dune", 72);
            Music.MusicKit.Song(db, 76, "Dusk", 72);
            Music.MusicKit.Item(db, 74, "channel", "Dune Channel", library: 910, audience: "everyone");
            Music.MusicKit.Video(db, 75, "Dune Video", 74, day: 1);
            R.Index(db);
        }, server: server);
        return (server, signedIn, new SearchViewModel(signedIn, new SearchRoute(query)));
    }

    [Fact]
    public async Task SearchSectionsFollowAppleOrderAndOpenTheRightScreens()
    {
        var (server, _, search) = Search("dune");
        await search.AppearAsync();
        await B.Until(() => search.Sections.Count == 8);

        Assert.Equal(["Movies", "TV", "Songs", "Albums", "Artists", "Videos", "Channels", "People"], search.Sections.Select(s => s.Title));
        Assert.Equal(["Dune"], search.Sections[0].Cards.Select(c => c.Title));
        Assert.Equal([new ItemRoute(B.Id(41)), new ItemRoute(B.Id(20))], search.Sections[1].Cards.Select(c => c.Route));
        // A title starting with the text comes first.
        Assert.Equal(["Dune Song", "Ads Dune"], search.Sections[2].Cards.Select(c => c.Title));
        Assert.Equal(new AlbumRoute(M(72)), search.Sections[2].Cards[0].Route);
        Assert.Equal(new AddTarget(PlaylistKind.Music, M(70)), search.Sections[2].Cards[0].Add);
        Assert.Equal(("Dune Album", new AlbumRoute(M(72))), (search.Sections[3].Cards.Single().Title, search.Sections[3].Cards[0].Route));
        Assert.Equal(new ArtistRoute(M(73)), search.Sections[4].Cards.Single().Route);
        Assert.Equal(new VideoRoute(M(75)), search.Sections[5].Cards.Single().Route);
        Assert.Equal(new ChannelRoute(M(74)), search.Sections[6].Cards.Single().Route);
        Assert.Equal(new PersonRoute(B.Id(80)), search.Sections[7].Cards[0].Route);
        Assert.Null(search.NoResultsText);
        Assert.Empty(server.Sent("GET", "/search"));
    }

    [Fact]
    public async Task ASongFoundPlaysAloneAndNothingElseDoes()
    {
        var (_, _, search) = Search("dune");
        var played = new List<MusicSong>();
        search.SongPlayRequested += played.Add;
        await search.AppearAsync();
        await B.Until(() => search.Sections.Count == 8);

        var song = search.Sections[2].Cards[0];
        Assert.True(search.Plays(song));
        Assert.DoesNotContain(search.Sections.Where(s => s.Key != "songs").SelectMany(s => s.Cards), search.Plays);
        search.PlayChosen(song);
        Assert.Equal((M(70), "Dune Album"), (Assert.Single(played).Id!.Value, played[0].AlbumTitle));
    }

    [Fact]
    public async Task OfflineTheReplicaStillAnswersAndAWatchChangeMarksWhatItFound()
    {
        var offline = new FakeServer().OnAsync("GET", "/search", _ => throw new HttpRequestException("offline"));
        var (_, signedIn, search) = Search("dune", offline);
        await search.AppearAsync();
        await B.Until(() => search.Sections.Count == 8);
        Assert.Null(search.SearchError);

        await R.Write(signedIn, db => R.State(db, 10, watched: true), ("watch_state", [Admin, B.Id(10)]));
        await B.Until(() => search.Sections[0].Cards.Single().WatchStep == Core.Format.WatchSteps.Watched);
    }

    [Fact]
    public async Task AKidFindsOnlyWhatItHears()
    {
        var signedIn = Seeded(db =>
        {
            db.Execute("INSERT INTO library (id, name, kind) VALUES (?1, 'Music', 'music')", M(900));
            Music.MusicKit.Item(db, 73, "artist", "Dune Artist");
            Music.MusicKit.Item(db, 72, "album", "Dune Album", 73);
            Music.MusicKit.Song(db, 70, "Dune Song", 72);
            Music.MusicKit.Song(db, 71, "Dune Explicit", 72);
            db.Execute("UPDATE item SET explicit = 1 WHERE id = ?1", M(71));
            R.Index(db);
        }, kid: true);
        var search = new SearchViewModel(signedIn, new SearchRoute("dune"));
        await search.AppearAsync();
        await B.Until(() => search.Sections.Count > 0);
        Assert.Equal(["Dune Song"], search.Sections.Single(s => s.Key == "songs").Cards.Select(c => c.Title));
    }

    [Fact]
    public async Task TypingWaitsForAPauseAndSearchesTheLastText()
    {
        var (_, _, search) = Search();
        await search.AppearAsync();
        Assert.Empty(search.Sections);

        search.Query = "du";
        await Task.Delay(100, TestContext.Current.CancellationToken);
        search.Query = "dune";
        await B.Until(() => search.Sections.Count == 8);
        Assert.DoesNotContain("Dusk", search.Sections.SelectMany(s => s.Cards).Select(c => c.Title));
    }

    [Fact]
    public async Task AnAnswerToOlderTextIsDroppedAndNothingFoundIsSaid()
    {
        var (_, _, search) = Search();
        await search.AppearAsync();

        search.Query = "dune";
        search.Query = "fast";
        await B.Until(() => search.NoResultsText is not null);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Equal("Nothing matches “fast”.", search.NoResultsText);
        Assert.Empty(search.Sections);
    }

    [Fact]
    public async Task BlankTextClearsTheResults()
    {
        var (_, _, search) = Search("dune");
        await search.AppearAsync();
        await B.Until(() => search.Sections.Count == 8);
        search.Query = "   ";
        await B.Until(() => search.Sections.Count == 0);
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
