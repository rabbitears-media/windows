using System.Text.Json;
using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Browse;

public class ItemViewModelTests
{
    private static readonly Guid Theatrical = B.Id(701);
    private static readonly Guid Directors = B.Id(702);

    /// <summary>A signed-in admin whose replica holds only what seed writes, its queue held unsent.</summary>
    private static SignedIn Seeded(Action<SqliteConnection> seed, bool kid = false, FakeServer? server = null, params string[] features)
    {
        var signedIn = R.SignIn(server, kid: kid, time: new ManualTime(), features: features);
        R.Write(signedIn, db =>
        {
            R.Clear(db);
            db.Execute($"""
                DELETE FROM credit; DELETE FROM person; DELETE FROM collection_movie; DELETE FROM collection; DELETE FROM occasion;
                DELETE FROM occasion_item; DELETE FROM media_file; DELETE FROM track;
                DELETE FROM {ReplicaPeople.Stored("watch_state")}; DELETE FROM {ReplicaPeople.Stored("favorite")};
                UPDATE server_info SET metadata_source = 'tmdb', metadata_mode = 'preferred';
                """);
            seed(db);
        }).Wait();
        return signedIn;
    }

    private static async Task<ItemViewModel> Shown(SignedIn signedIn, int id)
    {
        var vm = new ItemViewModel(signedIn, new ItemRoute(B.Id(id)));
        await vm.AppearAsync();
        return vm;
    }

    private static List<(string Operation, string Method, string Path, string? Body)> Sent(SignedIn signedIn) => Queued(signedIn.Sync.Replica.Folder);

    private static JsonElement Body(SignedIn signedIn, string operation) =>
        JsonDocument.Parse(Sent(signedIn).Single(a => a.Operation == operation).Body!).RootElement;

    /// <summary>An edition of an item with one file, its picture height and, when missing, its file gone.</summary>
    private static void Cut(SqliteConnection db, int item, int edition, int file, string? tag, long runtimeMs, int height = 1080, bool missing = false)
    {
        db.Execute("INSERT INTO edition (id, item_id, tag, runtime_ms) VALUES (?1, ?2, ?3, ?4)", B.Id(edition), B.Id(item), tag, runtimeMs);
        db.Execute("INSERT INTO media_file (id, size_bytes, missing_at) VALUES (?1, 1, ?2)", B.Id(file), missing ? 1 : null);
        db.Execute("INSERT INTO edition_file VALUES (?1, ?2)", B.Id(edition), B.Id(file));
        if (height > 0)
            db.Execute("INSERT INTO track (id, media_file_id, stream_index, kind, width, height) VALUES (?1, ?2, 0, 'video', ?3, ?4)",
                Guid.CreateVersion7(), B.Id(file), height * 16 / 9, height);
    }

    private static void Audio(SqliteConnection db, int track, int file, int index, string kind, string? language = null, int? channels = null, bool isDefault = false) =>
        db.Execute("INSERT INTO track (id, media_file_id, stream_index, kind, language, channels, is_default) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7)",
            B.Id(track), B.Id(file), index, kind, language, channels, isDefault);

    private static void Place(SqliteConnection db, int item, long positionMs, int? edition = null, bool watched = false, long? lastPlayed = null) =>
        db.Execute($"""
            INSERT OR REPLACE INTO {ReplicaPeople.Stored("watch_state")} (account_id, item_id, position_ms, watched, play_count, last_played_at, changed_at, edition_id)
            VALUES (?1, ?2, ?3, ?4, ?4, ?5, COALESCE(?5, 0), ?6)
            """, Admin, B.Id(item), positionMs, watched, lastPlayed, edition is null ? null : B.Id(edition.Value));

    /// <summary>A season of show, its episodes numbered as the season says.</summary>
    private static void Season(SqliteConnection db, int n, int show, int number, params int[] episodes)
    {
        R.Season(db, n, show, number, episodes);
        db.Execute("UPDATE item SET season_number = ?1 WHERE parent_id = ?2", number, B.Id(n));
    }

    private static void Quietly(SignedIn signedIn, Action<SqliteConnection> body) => R.Write(signedIn, body).Wait();

    private static string[] Titles(IEnumerable<Card> cards) => [.. cards.Select(c => c.Title)];

    // Movies.

    [Fact]
    public async Task AMovieSaysWhatItIsAndOffersItsEditions()
    {
        var vm = await Shown(Seeded(db =>
        {
            R.Movie(db, 10, "Lantern", 2001);
            Cut(db, 10, 701, 801, "Theatrical", 6_000_000);
            Cut(db, 10, 702, 802, "Director’s Cut", 7_200_000, height: 0);
        }), 10);

        Assert.Equal(DetailKind.Movie, vm.Kind);
        Assert.Equal("Lantern", vm.Title);
        Assert.Equal("1h 40m · 2001", vm.Line);
        Assert.Equal(["Theatrical", "Director’s Cut"], vm.Editions.Select(e => e.Name));
        Assert.Equal("1h 40m · 1080p", vm.Editions[0].Line);
        Assert.Equal(["Theatrical · 1h 40m · 1080p", "Director’s Cut · 2h"], vm.Editions.Select(e => e.Label));
        Assert.Equal(Theatrical, vm.SelectedEdition!.Id);
        Assert.True(vm.HasEditions);
        Assert.Equal("Play", vm.PlayLabel);
        Assert.True(vm.CanPlay);
        Assert.Equal(B.Id(10), vm.ItemId);
    }

    [Fact]
    public async Task AMovieHeadsItsPageWithItsYearRatingAndFactsEndingInTheTimeLeft()
    {
        var vm = await Shown(Seeded(db =>
        {
            R.Movie(db, 10, "Lantern", 2001, rating: "PG-13");
            R.Genre(db, 1, "Drama", 10);
            R.Genre(db, 2, "Crime", 10);
            Place(db, 10, 600_000);
        }), 10);

        Assert.Equal("Lantern (2001)", vm.HeadingTitle);
        Assert.Equal("PG-13", vm.Rating);
        Assert.Equal("1h 40m · Crime, Drama · 1h 30m left", vm.Facts);
        Assert.Equal(10, vm.ResumePercent);
        Assert.True(vm.HasPlay);
        Assert.Equal("", vm.PlaySpan);

        var unplayed = await Shown(Seeded(db => R.Movie(db, 10, "Lantern")), 10);
        Assert.Equal(("Lantern", null, "1h 40m", 0d), (unplayed.HeadingTitle, unplayed.Rating, unplayed.Facts, unplayed.ResumePercent));
    }

    [Fact]
    public async Task ResumeIsOfferedOnlyForTheEditionTheSavedPlaceBelongsTo()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Lantern", 2001);
            Cut(db, 10, 701, 801, "Theatrical", 6_000_000);
            Cut(db, 10, 702, 802, "Director’s Cut", 7_200_000);
            Place(db, 10, 600_000, edition: 702);
        });
        var routes = B.Navigated(signedIn);
        var vm = await Shown(signedIn, 10);

        Assert.Equal(Directors, vm.SelectedEdition!.Id);
        Assert.Equal("Resume", vm.PlayLabel);
        Assert.Equal("1h 40m · 2001 · 1h 30m left", vm.Line);
        Assert.Equal("", vm.PlayLine);
        Assert.True(vm.CanStartOver);
        Assert.True(vm.CanDismiss);
        vm.PlayCommand.Execute(null);
        var resume = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal((B.Id(10), (Guid?)Directors, (long?)null), (resume.ItemId, resume.EditionId, resume.PositionMs));

        vm.StartOverCommand.Execute(null);
        Assert.Equal(0, Assert.IsType<PlayerRoute>(routes[^1]).Request.PositionMs);

        vm.SelectedEdition = vm.Editions[0];
        Assert.Equal("Play", vm.PlayLabel);
        Assert.False(vm.CanStartOver);
        Assert.False(vm.CanDismiss);
        vm.PlayCommand.Execute(null);
        var other = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal((Theatrical, 0L), (other.EditionId, other.PositionMs));
    }

    [Fact]
    public async Task APlaceNamingNoEditionBelongsToTheDefaultAndASingleEditionAlwaysResumes()
    {
        var two = await Shown(Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            Cut(db, 10, 701, 801, "Theatrical", 6_000_000);
            Cut(db, 10, 702, 802, "Director’s Cut", 7_200_000);
            Place(db, 10, 600_000);
        }), 10);
        Assert.Equal("Resume", two.PlayLabel);
        two.SelectedEdition = two.Editions[1];
        Assert.Equal("Play", two.PlayLabel);

        var one = await Shown(Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            Cut(db, 10, 701, 801, null, 6_000_000);
            Place(db, 10, 600_000, edition: 702);
        }), 10);
        Assert.False(one.HasEditions);
        Assert.Equal("Resume", one.PlayLabel);
        Assert.True(one.CanStartOver);
    }

    [Fact]
    public async Task AWatchTogetherCarriesTheAudioPickOnlyWhileTheDefaultEditionIsChosen()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            Cut(db, 10, 701, 801, "Theatrical", 6_000_000);
            Cut(db, 10, 702, 802, "Director’s Cut", 7_200_000);
            Audio(db, 811, 801, 1, "audio", "eng", 6, isDefault: true);
            Audio(db, 812, 801, 2, "audio", "fra", 2);
            Audio(db, 815, 802, 1, "audio", "eng", 6, isDefault: true);
            Audio(db, 816, 802, 2, "audio", "spa", 2);
        });
        var routes = B.Navigated(signedIn);
        var vm = await Shown(signedIn, 10);
        Assert.Null(vm.TogetherAudioTrackId);

        vm.SelectedAudio = vm.AudioTracks[1];
        Assert.Equal(B.Id(812), vm.TogetherAudioTrackId);

        vm.SelectedEdition = vm.Editions[1];
        vm.SelectedAudio = vm.AudioTracks[1];
        vm.PlayCommand.Execute(null);
        Assert.Equal(B.Id(816), Assert.IsType<PlayerRoute>(routes[^1]).Request.AudioTrackId);
        Assert.Null(vm.TogetherAudioTrackId);
    }

    [Fact]
    public async Task AudioOffersTheTracksOfTheChosenEditionsFileAndPlaySendsOnlyAPick()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            Cut(db, 10, 701, 801, "Theatrical", 6_000_000);
            Cut(db, 10, 702, 802, "Director’s Cut", 7_200_000);
            Audio(db, 813, 802, 1, "audio", "eng", 2);
            Audio(db, 810, 801, 0, "video");
            Audio(db, 812, 801, 2, "audio", "fra", 2);
            Audio(db, 811, 801, 1, "audio", "eng", 6, isDefault: true);
            Audio(db, 814, 801, 3, "subtitle", "eng");
        });
        var routes = B.Navigated(signedIn);
        var vm = await Shown(signedIn, 10);

        Assert.True(vm.HasAudioChoices);
        Assert.Equal(["English · 5.1", "French · Stereo"], vm.AudioTracks.Select(a => a.Label));
        Assert.Equal(B.Id(811), vm.SelectedAudio!.Id);
        vm.PlayCommand.Execute(null);
        Assert.Null(Assert.IsType<PlayerRoute>(routes[^1]).Request.AudioTrackId);

        vm.SelectedAudio = vm.AudioTracks[1];
        vm.PlayCommand.Execute(null);
        Assert.Equal(B.Id(812), Assert.IsType<PlayerRoute>(routes[^1]).Request.AudioTrackId);

        // A pick names a track of one edition's file: another edition drops it.
        vm.SelectedEdition = vm.Editions[1];
        Assert.False(vm.HasAudioChoices);
        Assert.Empty(vm.AudioTracks);
        vm.PlayCommand.Execute(null);
        var cut = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal((Directors, (Guid?)null), (cut.EditionId, cut.AudioTrackId));
        vm.SelectedEdition = vm.Editions[0];
        Assert.Equal(B.Id(811), vm.SelectedAudio!.Id);
        vm.PlayCommand.Execute(null);
        Assert.Null(Assert.IsType<PlayerRoute>(routes[^1]).Request.AudioTrackId);
    }

    [Fact]
    public async Task AMovieWhoseEveryFileIsMissingCannotPlayButOneWithNoFileYetCan()
    {
        var gone = await Shown(Seeded(db =>
        {
            R.Movie(db, 10, "Gone");
            Cut(db, 10, 701, 801, null, 6_000_000, missing: true);
            R.Movie(db, 11, "Fresh");
        }), 10);
        Assert.False(gone.CanPlay);
    }

    [Fact]
    public async Task ATitleTheProfileMayNotOpenOrThatDoesNotExistShowsTheError()
    {
        var kid = Seeded(db => R.Movie(db, 10, "Adults only"), kid: true);
        Assert.NotNull((await Shown(kid, 10)).Error);
        Assert.NotNull((await Shown(Seeded(_ => { }), 99)).Error);
    }

    [Fact]
    public async Task MarkWatchedQueuesTheWriteAndTheLabelFollowsTheReplica()
    {
        var signedIn = Seeded(db => R.Movie(db, 10, "Lantern"));
        var vm = await Shown(signedIn, 10);
        Assert.Equal("Mark as Watched", vm.WatchedLabel);

        await vm.ToggleWatchedCommand.ExecuteAsync(null);

        await B.Until(() => vm.WatchedLabel == "Mark as Unwatched");
        var (operation, method, path, _) = Assert.Single(Sent(signedIn));
        Assert.Equal(("putWatchState", "PUT", $"/profiles/{Admin}/watch-state/{B.Id(10)}"), (operation, method, path));
        Assert.True(Body(signedIn, "putWatchState").GetProperty("watched").GetBoolean());
        Assert.Null(vm.Notice);
    }

    [Fact]
    public async Task TheStarIsReadAtLoadAndFavoritingQueuesThePutOrDelete()
    {
        var starred = await Shown(Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            R.Favorite(db, 10);
        }), 10);
        Assert.True(starred.IsFavorite);
        Assert.Equal("Unfavorite", starred.FavoriteLabel);

        var signedIn = Seeded(db => R.Movie(db, 10, "Lantern"));
        var vm = await Shown(signedIn, 10);
        Assert.Equal("Favorite", vm.FavoriteLabel);

        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        await B.Until(() => vm.IsFavorite);
        Assert.Equal("Unfavorite", vm.FavoriteLabel);
        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        await B.Until(() => !vm.IsFavorite);

        Assert.Equal([("putFavorite", "PUT"), ("deleteFavorite", "DELETE")], Sent(signedIn).Select(a => (a.Operation, a.Method)));
        Assert.All(Sent(signedIn), a => Assert.StartsWith($"/profiles/{Admin}/favorites/{B.Id(10)}?at=", a.Path));
    }

    [Fact]
    public async Task AWriteRefusedBeforeItIsQueuedShowsWhyAndQueuesNothing()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 31);
        });
        var vm = await Shown(signedIn, 20);
        Quietly(signedIn, db => db.Execute("DELETE FROM item WHERE id = ?1", B.Id(20)));

        await vm.ToggleWatchedCommand.ExecuteAsync(null);

        Assert.Equal("That title is no longer available.", vm.Notice);
        Assert.Empty(Sent(signedIn));
    }

    [Fact]
    public async Task DismissIsOfferedInProgressAndForgetsThePlace()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            Place(db, 10, 600_000);
        });
        var vm = await Shown(signedIn, 10);
        Assert.True(vm.CanDismiss);

        await vm.DismissCommand.ExecuteAsync(null);

        await B.Until(() => !vm.CanDismiss);
        var (operation, method, path, _) = Assert.Single(Sent(signedIn));
        Assert.Equal(("dismissWatchState", "DELETE"), (operation, method));
        Assert.StartsWith($"/profiles/{Admin}/watch-state/{B.Id(10)}/position?at=", path);
        Assert.Equal("Play", vm.PlayLabel);
    }

    [Fact]
    public async Task ForSetsOrClearsTheMarkForAnAdultAndDoesNotReadThePageAgain()
    {
        var signedIn = Seeded(db => R.Movie(db, 10, "Lantern"));
        var vm = await Shown(signedIn, 10);
        Assert.True(vm.CanSetFor);
        Assert.Equal("Adults", vm.ForName);
        Assert.Equal(["Adults", "Everyone", "Kids", "By rating"], vm.ForOptions.Select(o => o.Name));

        // A page read again would show this title; the write's own echo does not read it.
        Quietly(signedIn, db => db.Execute("UPDATE shown_metadata SET title = 'Changed' WHERE item_id = ?1", B.Id(10)));
        await vm.SetForCommand.ExecuteAsync(vm.ForOptions[2]);
        Assert.Equal("Kids", vm.ForName);
        Assert.Equal(Audience.Kids, vm.ForSetting);
        Assert.Equal("kids", Body(signedIn, "setAudience").GetProperty("audience").GetString());
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal("Lantern", vm.Title);

        await vm.SetForCommand.ExecuteAsync(vm.ForOptions[3]);
        Assert.Equal(["setAudience", "clearAudience"], Sent(signedIn).Select(a => a.Operation));
        Assert.Null(vm.ForSetting);
        Assert.Equal("Adults", vm.ForName);

        var kid = await Shown(Seeded(db => R.Movie(db, 10, "Lantern", audience: "kids"), kid: true), 10);
        Assert.False(kid.CanSetFor);
    }

    [Fact]
    public async Task ForOnASeasonOrEpisodeMarksItsShow()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 31);
        });
        var vm = await Shown(signedIn, 31);
        Assert.True(vm.CanSetFor);
        Assert.Equal("Adults", vm.ForName);

        await vm.SetForCommand.ExecuteAsync(vm.ForOptions[1]);

        Assert.Equal($"/items/{B.Id(20)}/audience", Assert.Single(Sent(signedIn)).Path);
        Assert.Equal("Everyone", vm.ForName);
        Assert.True((await Shown(signedIn, 21)).CanSetFor);
    }

    [Fact]
    public async Task CastAndCrewShowOncePerPersonWithAllTheirJobs()
    {
        void Credit(SqliteConnection db, int person, string name, string kind, int position, string? character = null, string? job = null)
        {
            db.Execute("INSERT OR IGNORE INTO person (id, name) VALUES (?1, ?2)", B.Id(person), name);
            db.Execute("INSERT INTO credit (id, item_id, person_id, kind, character, job, position) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7)",
                Guid.CreateVersion7(), B.Id(10), B.Id(person), kind, character, job, position);
        }
        void Credits(SqliteConnection db)
        {
            R.Movie(db, 10, "Lantern");
            Credit(db, 81, "Ada", "cast", 0, character: "Ray");
            Credit(db, 82, "Bo", "cast", 1, character: "Sam");
            Credit(db, 83, "Cy", "crew", 0, job: "Director");
            Credit(db, 83, "Cy", "crew", 1, job: "Writer");
            Credit(db, 84, "Di", "crew", 2, job: "Writer");
        }
        var signedIn = Seeded(Credits);
        var routes = B.Navigated(signedIn);
        var vm = await Shown(signedIn, 10);

        Assert.Equal([("Ada", "Ray"), ("Bo", "Sam")], vm.Cast.Select(c => (c.Title, c.Subtitle!)));
        Assert.Equal([("Cy", "Director, Writer"), ("Di", "Writer")], vm.Crew.Select(c => (c.Title, c.Subtitle!)));
        Assert.Equal(new PersonRoute(B.Id(83)), vm.Crew[0].Route);
        Assert.Equal(CardShape.Circle, vm.Cast[0].Shape);
        Assert.Empty(routes);

        // The server's own metadata alone names no credits.
        var local = Seeded(db =>
        {
            Credits(db);
            db.Execute("UPDATE server_info SET metadata_source = 'local', metadata_mode = 'only'");
        });
        var bare = await Shown(local, 10);
        Assert.Empty(bare.Cast);
        Assert.Empty(bare.Crew);
    }

    [Fact]
    public async Task RelatedCollectionsAndNeighborsAreListedWithoutTheTitleItself()
    {
        var vm = await Shown(Seeded(db =>
        {
            R.Movie(db, 9, "Part One", 2001);
            R.Movie(db, 10, "Part Two", 2002);
            R.Movie(db, 11, "Part Three", 2003);
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Saga')", B.Id(600));
            foreach (var n in new[] { 9, 10, 11 }) db.Execute("INSERT INTO collection_movie VALUES (?1, ?2)", B.Id(600), B.Id(n));
        }), 10);

        var shelf = Assert.Single(vm.RelatedShelves);
        Assert.Equal(["Part One", "Part Three"], Titles(shelf.Cards));
        Assert.Equal(new CollectionRoute(B.Id(600)), shelf.SeeAll);
        Assert.Equal("See all Saga", shelf.SeeAllLabel);
        Assert.Equal(("Part One", "Part Three"), (vm.Previous!.Title, vm.Next!.Title));
        Assert.Equal("Previous film", vm.PreviousLabel);
        Assert.Equal([("Next film", "Part Three"), ("Previous film", "Part One")], vm.Neighbors.Select(n => (n.Heading, n.Row.ListTitle)));
    }

    [Fact]
    public async Task AnEpisodesNeighborsAreItsShowsEpisodesAroundIt()
    {
        var vm = await Shown(Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 31, 32, 33);
        }), 32);

        Assert.Equal((B.Id(31).ToString(), B.Id(33).ToString()), (vm.Previous!.Key, vm.Next!.Key));
        Assert.Equal("Previous episode", vm.PreviousLabel);
        Assert.Equal([("Next episode", "Episode 3", B.Id(33)), ("Previous episode", "Episode 1", B.Id(31))], vm.Neighbors.Select(n => (n.Heading, n.Row.ListTitle, n.Row.Id)));
        Assert.Equal("5. Episode 5", (await Shown(Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 41, 42, 43, 44, 45);
        }), 45)).HeadingTitle);
        Assert.Empty(vm.RelatedShelves);
    }

    [Fact]
    public async Task OccasionsInSeasonListTheirOtherMembersByNameWithSeeAll()
    {
        var vm = await Shown(Seeded(db =>
        {
            R.Movie(db, 10, "Pumpkin");
            R.Movie(db, 12, "Ghost");
            R.Show(db, 20, "Alpha");
            db.Execute("INSERT INTO occasion (id, name, month, day, days_before, days_after) VALUES (?1, 'Year End', 12, 31, 5, 5)", B.Id(500));
            db.Execute("INSERT INTO occasion (id, name, month, day, days_before, days_after) VALUES (?1, 'Spring', 4, 1, 5, 5)", B.Id(501));
            db.Execute("INSERT INTO occasion_phrase VALUES (?1, 'Party time')", B.Id(500));
            foreach (var o in new[] { 500, 501 })
                foreach (var n in new[] { 10, 12, 20 }) db.Execute("INSERT INTO occasion_item VALUES (?1, ?2)", B.Id(o), B.Id(n));
        }), 10);

        var shelf = Assert.Single(vm.OccasionShelves);
        Assert.Equal("Year End", shelf.Title);
        Assert.Equal(["Alpha", "Ghost"], Titles(shelf.Cards));
        Assert.Equal(new OccasionRoute(B.Id(500)), shelf.SeeAll);
        Assert.Equal("See all Year End", shelf.SeeAllLabel);
    }

    [Fact]
    public async Task OnlyAMovieShowsOccasionsAndAnOccasionRowHoldsTwentyTitles()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Pumpkin");
            R.Show(db, 20, "Alpha");
            db.Execute("INSERT INTO occasion (id, name, month, day, days_before, days_after) VALUES (?1, 'Year End', 12, 31, 5, 5)", B.Id(500));
            db.Execute("INSERT INTO occasion_item VALUES (?1, ?2)", B.Id(500), B.Id(10));
            db.Execute("INSERT INTO occasion_item VALUES (?1, ?2)", B.Id(500), B.Id(20));
            for (var n = 1; n <= 25; n++)
            {
                R.Movie(db, 100 + n, $"Film {n:D2}");
                db.Execute("INSERT INTO occasion_item VALUES (?1, ?2)", B.Id(500), B.Id(100 + n));
            }
        });

        Assert.Empty((await Shown(signedIn, 20)).OccasionShelves);
        var cards = Assert.Single((await Shown(signedIn, 10)).OccasionShelves).Cards;
        Assert.Equal(20, cards.Count);
        Assert.Equal("Alpha", cards[0].Title);
    }

    // Shows and seasons.

    private static void Alpha(SqliteConnection db)
    {
        R.Show(db, 20, "Alpha");
        Season(db, 21, 20, 1, 31, 32);
        Season(db, 22, 20, 2, 33, 34);
    }

    [Fact]
    public async Task AShowPlaysTheNextEpisodeAndListsItsSeasonsWithTheirSteps()
    {
        var signedIn = Seeded(db =>
        {
            Alpha(db);
            Place(db, 31, 0, watched: true, lastPlayed: 1);
            Place(db, 32, 600_000, lastPlayed: 2);
        });
        var routes = B.Navigated(signedIn);
        var vm = await Shown(signedIn, 20);

        Assert.Equal(DetailKind.Show, vm.Kind);
        Assert.Equal("45m · 2 seasons", vm.Line);
        Assert.Equal(WatchSteps.Container(4, 1, true), vm.WatchStep);
        Assert.Equal([("Season 1", WatchSteps.Container(2, 1, true)), ("Season 2", WatchSteps.Container(2, 0, false))], vm.Seasons.Select(s => (s.Title, s.WatchStep)));
        Assert.Equal(B.Id(32), vm.NextUp!.Id);
        Assert.Equal("Resume", vm.PlayLabel);
        Assert.StartsWith("S1 E2 · Episode 2 · ", vm.PlayLine);
        vm.PlayCommand.Execute(null);
        Assert.Equal(B.Id(32), Assert.IsType<PlayerRoute>(routes[^1]).Request.ItemId);
        Assert.True(vm.CanShuffle);
        Assert.False(vm.CanDismiss);
        Assert.False(vm.CanStartOver);
    }

    [Fact]
    public async Task MarkingAShowWatchedQueuesItsEpisodesAndTheStepsFollow()
    {
        var signedIn = Seeded(Alpha);
        var vm = await Shown(signedIn, 20);
        Assert.Equal("Mark as Watched", vm.WatchedLabel);

        await vm.ToggleWatchedCommand.ExecuteAsync(null);

        await B.Until(() => vm.WatchStep == WatchSteps.Watched);
        Assert.All(vm.Seasons, s => Assert.Equal(WatchSteps.Watched, s.WatchStep));
        Assert.Equal("Mark as Unwatched", vm.WatchedLabel);
        var body = Body(signedIn, "putWatchStates");
        Assert.Equal([B.Id(31), B.Id(32), B.Id(33), B.Id(34)], body.GetProperty("itemIds").EnumerateArray().Select(e => e.GetGuid()));
        Assert.True(body.GetProperty("watched").GetBoolean());
    }

    [Theory]
    [InlineData("", 41)]
    [InlineData("a", 42)]
    [InlineData("ab", 43)]
    [InlineData("abc", 41)]
    [InlineData("ac", 42)]
    public async Task ASeasonPlaysTheEpisodeInProgressElseTheOneAfterTheLastWatchedElseTheFirstUnwatched(string watched, int expected)
    {
        var vm = await Shown(Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 41, 42, 43);
            if (watched.Contains('a')) Place(db, 41, 0, watched: true, lastPlayed: 1);
            if (watched.Contains('b')) Place(db, 42, 0, watched: true, lastPlayed: 2);
            if (watched.Contains('c')) Place(db, 43, 0, watched: true, lastPlayed: 3);
        }), 21);

        Assert.Equal(DetailKind.Season, vm.Kind);
        Assert.Equal(B.Id(expected), vm.NextUp!.Id);
    }

    [Fact]
    public async Task ASeasonResumesTheEpisodeInProgressBeforeAnyOtherAndOffersNoStartOver()
    {
        var vm = await Shown(Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 41, 42, 43);
            Place(db, 41, 0, watched: true, lastPlayed: 2);
            Place(db, 43, 600_000, lastPlayed: 1);
        }), 21);

        Assert.Equal(B.Id(43), vm.NextUp!.Id);
        Assert.Equal("Resume", vm.PlayLabel);
        Assert.False(vm.CanStartOver);
        Assert.Equal(["Episode 1", "Episode 2", "Episode 3"], vm.Episodes.Select(e => e.Title));
        Assert.Equal("Season 1", vm.Title);
        Assert.Equal("Alpha", vm.Eyebrow);
    }

    [Fact]
    public async Task ASeasonsHeadingAndEpisodeListSayWhatPlayStartsAndHowMuchIsLeft()
    {
        var vm = await Shown(Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 2, 41, 42, 43);
            Place(db, 42, 600_000, lastPlayed: 1);
        }), 21);

        Assert.Equal(("Season 2", "45m · 3 episodes · 20m left"), (vm.HeadingTitle, vm.Facts));
        Assert.Equal("S2 E2 · Episode 2", vm.PlaySpan);
        Assert.True(vm.HasPlay);
        Assert.Equal([("1. Episode 1", false, "30m"), ("2. Episode 2", true, "30m · 20m left"), ("3. Episode 3", false, "30m")],
            vm.Episodes.Select(e => (e.ListTitle, e.Current, e.Line)));

        var show = await Shown(Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 41, 42);
        }), 20);
        Assert.Equal(("Alpha", "45m · 1 season"), (show.HeadingTitle, show.Facts));
    }

    [Fact]
    public async Task AnEpisodeWithNoFileIsNotSkippedAsWhatSeasonPlayStarts()
    {
        var vm = await Shown(Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 41, 42);
            Cut(db, 41, 701, 801, null, 1_800_000, missing: true);
        }), 21);

        Assert.Equal(B.Id(41), vm.NextUp!.Id);
        Assert.False(vm.CanPlay);
        Assert.True(vm.Episodes[0].Unavailable);
    }

    [Fact]
    public async Task ShuffleQueuesEveryEpisodeWithAFileOnceAndStartsEachFromTheTop()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 41, 42, 43, 44);
            Cut(db, 42, 701, 801, null, 1_800_000, missing: true);
        });
        var routes = B.Navigated(signedIn);
        var vm = await Shown(signedIn, 21);
        Assert.True(vm.CanShuffle);

        await vm.ShuffleCommand.ExecuteAsync(null);

        var request = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal(0, request.PositionMs);
        Assert.Equal([B.Id(41), B.Id(43), B.Id(44)], request.Queue!.Append(request.ItemId).Order());
        Assert.Equal(2, request.Queue!.Count);
    }

    [Fact]
    public async Task ShufflingAShowReadsEverySeasonsEpisodes()
    {
        var signedIn = Seeded(Alpha);
        var routes = B.Navigated(signedIn);
        var vm = await Shown(signedIn, 20);
        await vm.ShuffleCommand.ExecuteAsync(null);
        var request = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal([B.Id(31), B.Id(32), B.Id(33), B.Id(34)], request.Queue!.Append(request.ItemId).Order());
    }

    [Fact]
    public async Task AnEpisodeNamesItsShowAndLinksToItAndItsSeason()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 41, 42, 43, 44, 45);
        });
        var routes = B.Navigated(signedIn);
        var vm = await Shown(signedIn, 45);

        Assert.Equal(DetailKind.Episode, vm.Kind);
        Assert.Equal("Episode 5", vm.Title);
        Assert.Equal("Alpha · S1 E5", vm.Eyebrow);
        Assert.Equal("Next episode", vm.NextLabel);
        vm.GoToShowCommand.Execute(null);
        vm.GoToSeasonCommand.Execute(null);
        Assert.Equal<Route>([new ItemRoute(B.Id(20)), new ItemRoute(B.Id(21))], routes);
    }

    // The details block.

    /// <summary>A movie with one file of two audio tracks and a subtitle, its picture 4K HDR10.</summary>
    private static void Detailed(SqliteConnection db, int item = 10)
    {
        R.Movie(db, item, "Lantern", 2001);
        Cut(db, item, 701, 801, "Theatrical", 6_000_000, height: 2160);
        db.Execute("UPDATE media_file SET size_bytes = 2854000000, bitrate = 38000000 WHERE id = ?1", B.Id(801));
        db.Execute("UPDATE track SET hdr_format = 'hdr10', codec = 'hevc' WHERE media_file_id = ?1 AND kind = 'video'", B.Id(801));
        Audio(db, 811, 801, 1, "audio", "eng", 6, isDefault: true);
        Audio(db, 812, 801, 2, "audio", "fra", 2);
        Audio(db, 813, 801, 3, "subtitle", "eng");
        Audio(db, 814, 801, 4, "subtitle", "fra");
        db.Execute("INSERT INTO chapter (id, media_file_id, position, start_ms) VALUES (?1, ?2, 0, 0)", B.Id(820), B.Id(801));
    }

    private static CapabilitySnapshot Snapshot() =>
        RabbitEars.Core.Playback.Capabilities.Snapshot(new RabbitEars.Core.Playback.DecoderSupport(true, true, true, true, true), new RabbitEars.Core.Playback.DeviceFacts(ClientName.Windows, 1920, 1080), true,
            RabbitEars.Core.Playback.QualityChoice.Auto);

    [Fact]
    public async Task AMoviesDetailsListItsFilesAudioSubtitlesVideoAndSize()
    {
        var vm = await Shown(Seeded(db => Detailed(db)), 10);

        Assert.Equal(
            [new("Audio", "English · 5.1"), new("Subtitles", "English, French"), new("Video", "4K HDR10 · HEVC · 38 Mb/s"), new("File", "2.85 GB")],
            vm.Details);
        Assert.Equal("4K · HDR10 · English · 5.1 · English, French", vm.FormatLine);
        Assert.Equal(["4K", "HDR10", "English · 5.1", "English, French"], vm.FormatParts.Select(p => p.Text));

        // Audio says the track Play starts.
        vm.SelectedAudio = vm.AudioTracks[1];
        Assert.Equal(new DetailRow("Audio", "French · Stereo"), vm.Details[0]);
    }

    [Fact]
    public async Task AnEpisodesDetailsHaveNoFileAndNameItsFirstThreeGuestStars()
    {
        void Guest(SqliteConnection db, int person, string name, int position)
        {
            db.Execute("INSERT OR IGNORE INTO person (id, name) VALUES (?1, ?2)", B.Id(person), name);
            db.Execute("INSERT INTO credit (id, item_id, person_id, kind, position) VALUES (?1, ?2, ?3, 'cast', ?4)", Guid.CreateVersion7(), B.Id(42), B.Id(person), position);
        }
        var vm = await Shown(Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 41, 42);
            Cut(db, 42, 701, 801, null, 1_800_000);
            Guest(db, 81, "Ada", 0);
            Guest(db, 82, "Bo", 1);
            Guest(db, 83, "Cy", 2);
            Guest(db, 84, "Di", 3);
        }), 42);

        Assert.Equal("Ada, Bo, Cy", vm.GuestStars);
        Assert.Equal(["Video"], vm.Details.Select(d => d.Label));
        Assert.Equal(new DetailRow("Guest stars", "Ada, Bo, Cy"), vm.TvDetails[0]);
        var movie = await Shown(Seeded(db => Detailed(db)), 10);
        Assert.Equal("", movie.GuestStars);
        Assert.DoesNotContain(movie.TvDetails, d => d.Label == "Guest stars");
    }

    [Fact]
    public async Task ASeasonsAndEpisodesEyebrowLinksItsShowAndSeasonAndAMoviesCollectionsLinkToThem()
    {
        var shows = await Shown(Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 2, 41, 42);
        }), 42);
        Assert.Equal<DetailLink>([new("Alpha", new ItemRoute(B.Id(20))), new("Season 2", new ItemRoute(B.Id(21))) { Lead = " · " }], shows.EyebrowLinks);

        var season = await Shown(Seeded(db =>
        {
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 2, 41, 42);
        }), 21);
        Assert.Equal<DetailLink>([new("Alpha", new ItemRoute(B.Id(20)))], season.EyebrowLinks);

        var movie = await Shown(Seeded(db =>
        {
            R.Movie(db, 9, "Part One", 2001);
            R.Movie(db, 10, "Part Two", 2002);
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Saga')", B.Id(600));
            foreach (var n in new[] { 9, 10 }) db.Execute("INSERT INTO collection_movie VALUES (?1, ?2)", B.Id(600), B.Id(n));
        }), 10);
        Assert.Empty(movie.EyebrowLinks);
        Assert.Equal<DetailLink>([new("Saga", new CollectionRoute(B.Id(600)))], movie.CollectionLinks);
    }

    [Fact]
    public async Task PlayabilityIsAskedOnceAndSaysHowTheServerPlaysItOnThisDevice()
    {
        var server = new FakeServer().Json("POST", "/items/{id}/playability", """{"verdict":"remux"}""");
        var signedIn = Seeded(db => Detailed(db), server: server);
        var vm = new ItemViewModel(signedIn, new ItemRoute(B.Id(10)));
        vm.Attach(() => Task.FromResult(Snapshot()));
        await vm.AppearAsync();
        await Until(() => vm.PlayabilityLine.Length > 0);

        Assert.Equal("Remux on this device", vm.PlayabilityLine);
        Assert.False(vm.PlayabilityDirect);
        Assert.Equal("4K HDR10 · HEVC · 38 Mb/s", vm.Details.Single(d => d.Label == "Video").Value);
        Assert.Equal("4K HDR10 · HEVC · 38 Mb/s · Remux on this device", vm.TvDetails.Single(d => d.Label == "Video").Value);
        await vm.ReloadAsync();
        Assert.Single(server.Sent("POST", "/items/{id}/playability"));
    }

    [Fact]
    public async Task PlayabilityIsNotAskedOfflineNorOfAShowAndIsAskedOnceTheServerAnswers()
    {
        var server = new FakeServer().Json("POST", "/items/{id}/playability", """{"verdict":"direct_play"}""");
        var signedIn = Seeded(db =>
        {
            Detailed(db);
            R.Show(db, 20, "Alpha");
            Season(db, 21, 20, 1, 41);
        }, server: server);
        await server.ReachAsync(signedIn, false);
        var vm = new ItemViewModel(signedIn, new ItemRoute(B.Id(10)));
        vm.Attach(() => Task.FromResult(Snapshot()));
        await vm.AppearAsync();
        var show = new ItemViewModel(signedIn, new ItemRoute(B.Id(20)));
        show.Attach(() => Task.FromResult(Snapshot()));
        await show.AppearAsync();
        Assert.Equal("", vm.PlayabilityLine);

        await server.ReachAsync(signedIn, true);
        await Until(() => vm.PlayabilityLine.Length > 0);
        Assert.Equal("Direct play on this device", vm.PlayabilityLine);
        Assert.Equal("", show.PlayabilityLine);
        Assert.Single(server.Sent("POST", "/items/{id}/playability"));
    }

    [Fact]
    public async Task APlayabilityTheServerRefusesLeavesTheLineOutAndABareDetailsPageAsksNothing()
    {
        var server = new FakeServer().Json("POST", "/items/{id}/playability", """{"code":"not_found","message":"No."}""", 404);
        var signedIn = Seeded(db => Detailed(db), server: server);
        var vm = new ItemViewModel(signedIn, new ItemRoute(B.Id(10)));
        vm.Attach(() => Task.FromResult(Snapshot()));
        await vm.AppearAsync();
        await Until(() => server.Sent("POST", "/items/{id}/playability").Count == 1);
        Assert.Equal("", vm.PlayabilityLine);
        Assert.Null(vm.Error);

        var bare = new FakeServer();
        await Shown(Seeded(db => Detailed(db), server: bare), 10);
        Assert.Empty(bare.Sent("POST", "/items/{id}/playability"));
    }

    [Fact]
    public async Task ANeighborReplacesThePageInsteadOfOpeningOverIt()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 9, "Part One", 2001);
            R.Movie(db, 10, "Part Two", 2002);
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Saga')", B.Id(600));
            foreach (var n in new[] { 9, 10 }) db.Execute("INSERT INTO collection_movie VALUES (?1, ?2)", B.Id(600), B.Id(n));
        });
        var (opened, replaced) = (B.Navigated(signedIn), new List<Route>());
        signedIn.Navigator.ReplaceRequested += replaced.Add;
        var vm = await Shown(signedIn, 10);

        vm.ReplaceWithCommand.Execute(vm.Previous);
        Assert.Equal<Route>([new ItemRoute(B.Id(9))], replaced);
        Assert.Empty(opened);
    }

    private static Task Until(Func<bool> condition) => RabbitEars.Core.Tests.Sync.SyncKit.Until(condition);

    // Following the replica.

    [Fact]
    public async Task AWatchChangeReadsOnlyTheMarksOfWhatItNamesAndNeverThePage()
    {
        var signedIn = Seeded(Alpha);
        var vm = await Shown(signedIn, 20);
        Quietly(signedIn, db => db.Execute("UPDATE shown_metadata SET title = 'Changed' WHERE item_id = ?1", B.Id(20)));

        // An episode of the show names its season and show.
        await R.Write(signedIn, db => Place(db, 33, 0, watched: true, lastPlayed: 1), ("watch_state", [Admin, B.Id(33)]));

        await B.Until(() => vm.NextUp!.Id == B.Id(34) && vm.Seasons[1].WatchStep == WatchSteps.Container(2, 1, false));
        Assert.Equal(WatchSteps.Container(4, 1, false), vm.WatchStep);
        Assert.Equal("Alpha", vm.Title);
    }

    [Fact]
    public async Task AWatchChangeNamingNothingOnThePageIsPassedOver()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            R.Movie(db, 11, "Other");
        });
        var vm = await Shown(signedIn, 10);

        // This state is not announced, so only a change naming the movie could show it.
        Quietly(signedIn, db => Place(db, 10, 0, watched: true, lastPlayed: 1));
        await R.Write(signedIn, db => Place(db, 11, 0, watched: true, lastPlayed: 1), ("watch_state", [Admin, B.Id(11)]));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal("Mark as Watched", vm.WatchedLabel);

        await R.Write(signedIn, _ => { }, ("watch_state", [Admin, B.Id(10)]));
        await B.Until(() => vm.WatchedLabel == "Mark as Unwatched");
    }

    [Fact]
    public async Task AHiddenPageDoesNoWorkForAChangeAndReadsItselfWhenShownAgain()
    {
        var signedIn = Seeded(db => R.Movie(db, 10, "Lantern"));
        var vm = await Shown(signedIn, 10);
        vm.Disappear();

        await R.Write(signedIn, db => Place(db, 10, 0, watched: true, lastPlayed: 1), ("watch_state", [Admin, B.Id(10)]));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal("Mark as Watched", vm.WatchedLabel);

        await vm.AppearAsync();
        Assert.Equal("Mark as Unwatched", vm.WatchedLabel);
    }

    [Fact]
    public async Task ALibraryChangeReadsThePageAgain()
    {
        var signedIn = Seeded(db => R.Movie(db, 10, "Lantern"));
        var vm = await Shown(signedIn, 10);

        await R.Write(signedIn, db => db.Execute("UPDATE shown_metadata SET title = 'Renamed' WHERE item_id = ?1", B.Id(10)), ("item", [B.Id(10)]));

        await B.Until(() => vm.Title == "Renamed");
    }

    [Fact]
    public async Task AStarChangeReadsTheStarAlone()
    {
        var signedIn = Seeded(db => R.Movie(db, 10, "Lantern"));
        var vm = await Shown(signedIn, 10);
        Quietly(signedIn, db => db.Execute("UPDATE shown_metadata SET title = 'Renamed' WHERE item_id = ?1", B.Id(10)));

        await R.Write(signedIn, db => R.Favorite(db, 10), ("favorite", [Admin, B.Id(10)]));

        await B.Until(() => vm.IsFavorite);
        Assert.Equal("Lantern", vm.Title);
    }

    // Runs.

    private static void Run(SqliteConnection db, int show, int? episode, int seq) =>
        db.Execute($"INSERT OR REPLACE INTO {ReplicaPeople.Stored("show_progress")} (account_id, show_id, item_id, seq, started_at, changed_at) VALUES (?1, ?2, ?3, ?4, 1, 1)",
            Admin, B.Id(show), episode is { } e ? B.Id(e) : null, seq);

    /// <summary>Alpha's season 1 holds episodes 41 to 43 and its season 2 episodes 44 and 45; the first n episodes are watched.</summary>
    private static void Alpha(SqliteConnection db, int watched, int? runAt = null)
    {
        R.Show(db, 20, "Alpha");
        Season(db, 21, 20, 1, 41, 42, 43);
        Season(db, 22, 20, 2, 44, 45);
        for (var i = 0; i < watched; i++) Place(db, 41 + i, 0, watched: true, lastPlayed: i + 1);
        if (runAt is { } at) Run(db, 20, at, at - 41);
    }

    [Theory]
    [InlineData(0, null, "Start", 41)]
    [InlineData(2, null, "Continue", 43)]
    [InlineData(5, null, "Rewatch", 41)]
    [InlineData(2, 42, "Continue", 42)]
    public async Task AShowsButtonStartsContinuesOrRewatchesAndPlaysItsEpisodeForItsShow(int watched, int? runAt, string label, int plays)
    {
        var signedIn = Seeded(db => Alpha(db, watched, runAt), features: "show-runs");
        var routes = B.Navigated(signedIn);
        var vm = await Shown(signedIn, 20);

        Assert.Equal(label, vm.PlayLabel);
        Assert.Equal(B.Id(plays), vm.NextUp!.Id);
        vm.PlayCommand.Execute(null);

        Assert.Equal(new PlayerRoute(new PlayRequest(B.Id(plays)) { ShowId = B.Id(20) }), Assert.Single(routes));
    }

    [Fact]
    public async Task AButtonWithAResumePositionOnItsEpisodeResumesIt()
    {
        var signedIn = Seeded(db =>
        {
            Alpha(db, 1, 42);
            Place(db, 42, 600_000, lastPlayed: 9);
        }, features: "show-runs");
        var routes = B.Navigated(signedIn);
        var vm = await Shown(signedIn, 20);

        vm.PlayCommand.Execute(null);

        Assert.Equal("Continue", vm.PlayLabel);
        var play = ((PlayerRoute)Assert.Single(routes)).Request;
        Assert.Equal((B.Id(42), B.Id(20), null), (play.ItemId, play.ShowId, play.PositionMs));
    }

    [Fact]
    public async Task ASeasonsButtonReadsTheShowsRunWhereItIsInTheSeasonElseItsOwnEpisodes()
    {
        var signedIn = Seeded(db => Alpha(db, 2, 43), features: "show-runs");
        var routes = B.Navigated(signedIn);

        var first = await Shown(signedIn, 21);
        var second = await Shown(signedIn, 22);
        first.PlayCommand.Execute(null);
        second.PlayCommand.Execute(null);

        Assert.Equal(("Continue", "Start"), (first.PlayLabel, second.PlayLabel));
        Assert.Equal([new PlayerRoute(new PlayRequest(B.Id(43)) { ShowId = B.Id(20) }), new PlayerRoute(new PlayRequest(B.Id(44)) { ShowId = B.Id(20) })], routes);
    }

    [Fact]
    public async Task AServerWithoutRunsKeepsTodaysLabelsAndSendsNoShowId()
    {
        var signedIn = Seeded(db =>
        {
            Alpha(db, 2);
            Place(db, 43, 600_000, lastPlayed: 9);
        });
        var routes = B.Navigated(signedIn);
        var show = await Shown(signedIn, 20);
        var season = await Shown(signedIn, 21);

        show.PlayCommand.Execute(null);
        season.PlayCommand.Execute(null);

        Assert.Equal(("Resume", "Resume"), (show.PlayLabel, season.PlayLabel));
        Assert.Equal([null, null], routes.Select(r => ((PlayerRoute)r).Request.ShowId));
    }

    [Fact]
    public async Task AnEpisodePlayedFromItsPageOrItsRowSendsNoShowId()
    {
        var signedIn = Seeded(db => Alpha(db, 1, 42), features: "show-runs");
        var routes = B.Navigated(signedIn);
        var season = await Shown(signedIn, 21);
        var episode = await Shown(signedIn, 42);

        season.PlayEpisodeCommand.Execute(season.Episodes[2]);
        episode.PlayCommand.Execute(null);

        Assert.Equal([new PlayerRoute(new PlayRequest(B.Id(43))), new PlayerRoute(new PlayRequest(B.Id(42)))], routes);
    }

    [Fact]
    public async Task DismissOnAShowOrSeasonWithAnActiveRunEndsItAndClearsTheEpisodesPosition()
    {
        var signedIn = Seeded(db =>
        {
            Alpha(db, 1, 42);
            Place(db, 42, 600_000, lastPlayed: 9);
        }, features: "show-runs");
        var show = await Shown(signedIn, 20);
        var idle = await Shown(Seeded(db => Alpha(db, 0), features: "show-runs"), 20);

        Assert.True(show.CanDismiss);
        Assert.False(idle.CanDismiss);
        await show.DismissCommand.ExecuteAsync(null);

        var (operation, _, path, _) = Assert.Single(Sent(signedIn));
        Assert.Equal("deleteShowRun", operation);
        Assert.Contains("clearPosition=true", path);
        Assert.Equal(0L, await signedIn.Sync.Replica.ReadAsync(db => db.Long("SELECT position_ms FROM watch_state WHERE account_id = ?1 AND item_id = ?2", Admin, B.Id(42))));
        Assert.Equal(0L, await signedIn.Sync.Replica.ReadAsync(db => db.Long($"SELECT count(*) FROM {ReplicaPeople.Stored("show_progress")} WHERE show_id = ?1", B.Id(20))));
    }

    [Fact]
    public async Task AnItemWithAResumePositionOffersMarkAsWatchedEvenWhenItWasWatchedBefore()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            Place(db, 10, 600_000, watched: true);
        });
        var vm = await Shown(signedIn, 10);
        var plain = await Shown(Seeded(db =>
        {
            R.Movie(db, 10, "Lantern");
            Place(db, 10, 0, watched: true);
        }), 10);

        Assert.Equal(("Mark as Watched", "Mark as Unwatched"), (vm.WatchedLabel, plain.WatchedLabel));
        await vm.ToggleWatchedCommand.ExecuteAsync(null);
        Assert.True(Body(signedIn, "putWatchState").GetProperty("watched").GetBoolean());
    }

    // Recorded servers.

    public static TheoryData<string> Sets => [.. Contract.Sets];

    [Theory]
    [MemberData(nameof(Sets))]
    public async Task EveryRecordedTitleOpens(string set)
    {
        var profile = JsonDocument.Parse(Contract.Read(set, "getMe.json")).RootElement.GetProperty("activeProfileId").GetGuid();
        var signedIn = Contract.Server(set).SignIn(new Me
        {
            ActiveProfileId = profile,
            Profiles = [new Account { Id = profile, Name = "Me", Kind = AccountKind.Adult }],
        }, set: set, time: new ManualTime());
        var ids = await signedIn.Sync.Replica.ReadAsync(db =>
            db.Rows("SELECT id FROM item WHERE kind IN ('movie', 'show', 'season', 'episode')", r => Sql.Id((byte[])r.GetValue(0))));
        Assert.NotEmpty(ids);

        foreach (var id in ids)
        {
            var vm = new ItemViewModel(signedIn, new ItemRoute(id));
            await vm.AppearAsync();
            Assert.Null(vm.Error);
            Assert.NotEqual("", vm.Title);
        }
    }
}
