using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Browse;

public class LibraryViewModelTests
{
    /// <summary>A signed-in admin whose replica holds only what seed writes.</summary>
    private static SignedIn Seeded(Action<Microsoft.Data.Sqlite.SqliteConnection> seed, bool kid = false, bool hideKids = false, TimeProvider? time = null)
    {
        var signedIn = R.SignIn(kid: kid, hideKids: hideKids, time: time);
        R.Write(signedIn, db =>
        {
            R.Clear(db);
            seed(db);
        }).Wait();
        return signedIn;
    }

    private static async Task<LibraryViewModel> Shown(SignedIn signedIn, LibraryKind kind = LibraryKind.Movies)
    {
        var library = new LibraryViewModel(signedIn, new LibraryRoute(kind));
        await library.AppearAsync();
        return library;
    }

    private static string[] Titles(LibraryViewModel library) => library.Items.Select(c => c.Title).ToArray();

    [Fact]
    public async Task ReadsEveryTitleOfTheKindNewestFirstAndShowsItAPageAtATime()
    {
        var library = await Shown(Seeded(db =>
        {
            for (var i = 1; i <= 130; i++) R.Movie(db, 100 + i, $"Movie {i}");
            R.Show(db, 10, "Alpha");
        }));

        Assert.Equal(60, library.Items.Count);
        Assert.Equal("Movie 130", library.Items[0].Title);
        Assert.Equal("130 movies", library.CountText);
        Assert.True(library.HasMore);
        await library.LoadMoreAsync();
        await library.LoadMoreAsync();
        Assert.Equal(130, library.Items.Count);
        Assert.False(library.HasMore);
    }

    [Fact]
    public async Task TheTvLibraryReadsShowsAndNamesItself()
    {
        var library = await Shown(Seeded(db =>
        {
            R.Show(db, 10, "Alpha");
            R.Movie(db, 11, "Bravo");
        }), LibraryKind.Tv);
        Assert.Equal("TV", library.Title);
        Assert.Equal(["Alpha"], Titles(library));
        Assert.Equal("1 show", library.CountText);
    }

    [Fact]
    public void OnlyTheMoviesLibraryOffersCollections()
    {
        var signedIn = R.SignIn();
        Assert.True(new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Movies)).OffersCollections);
        Assert.False(new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Tv)).OffersCollections);
    }

    [Fact]
    public async Task TitleSortsNumbersByValueAndReversesByChoosingItAgainOrTheToggle()
    {
        var library = await Shown(Seeded(db =>
        {
            R.Movie(db, 11, "Part 10");
            R.Movie(db, 12, "Part 2");
            R.Movie(db, 13, "alpha");
        }));

        library.ChooseSortCommand.Execute(LibrarySort.Title);
        await B.Until(() => Titles(library).SequenceEqual(["alpha", "Part 2", "Part 10"]));
        Assert.False(library.Reversed);
        library.ChooseSortCommand.Execute(LibrarySort.Title);
        await B.Until(() => Titles(library).SequenceEqual(["Part 10", "Part 2", "alpha"]));
        Assert.True(library.Reversed);
        library.SetReversedCommand.Execute(false);
        await B.Until(() => Titles(library).SequenceEqual(["alpha", "Part 2", "Part 10"]));
        // Another sort starts in its own default direction.
        library.SetReversedCommand.Execute(true);
        library.ChooseSortCommand.Execute(LibrarySort.RecentlyAdded);
        Assert.False(library.Reversed);
    }

    [Fact]
    public async Task TheSortPickerKeepsTheCurrentSortAsItIsAndStartsAnotherInItsDefaultDirection()
    {
        var library = await Shown(Seeded(db => R.Movie(db, 11, "Alpha")));

        Assert.Equal("Sort: Recently added", library.SortLabel);
        library.SetSortCommand.Execute(LibrarySort.Title);
        Assert.Equal("Sort: Title", library.SortLabel);
        library.SetReversedCommand.Execute(true);
        library.SetSortCommand.Execute(LibrarySort.Title);
        Assert.Equal((LibrarySort.Title, true), (library.Sort, library.Reversed));
        library.SetSortCommand.Execute(LibrarySort.Released);
        Assert.Equal((LibrarySort.Released, false), (library.Sort, library.Reversed));
    }

    [Fact]
    public async Task ReleasedSortsNewestYearFirstWithUndatedLastEitherWay()
    {
        var library = new LibraryViewModel(Seeded(db =>
        {
            R.Movie(db, 11, "Old", 1999);
            R.Movie(db, 12, "Undated");
            R.Movie(db, 13, "New", 2024);
        }), new LibraryRoute(LibraryKind.Movies));
        library.ChooseSortCommand.Execute(LibrarySort.Released);
        await library.AppearAsync();
        Assert.Equal(["New", "Old", "Undated"], Titles(library));
        library.ChooseSortCommand.Execute(LibrarySort.Released);
        await B.Until(() => Titles(library).SequenceEqual(["Old", "New", "Undated"]));
    }

    [Fact]
    public async Task TiesFallToTheLatestAddedThenTheLatestId()
    {
        var library = new LibraryViewModel(Seeded(db =>
        {
            R.Title(db, 11, "movie", "Same", 2000, addedAt: 5);
            R.Title(db, 12, "movie", "Same", 2000, addedAt: 5);
            R.Title(db, 13, "movie", "Same", 2000, addedAt: 9);
        }), new LibraryRoute(LibraryKind.Movies));
        library.ChooseSortCommand.Execute(LibrarySort.Released);
        await library.AppearAsync();
        Assert.Equal([B.Id(13), B.Id(12), B.Id(11)], library.Items.Select(c => Guid.Parse(c.Key)));
    }

    [Fact]
    public async Task SortIsKeptPerProfileAndKindAndFiltersForTheSignIn()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 11, "Alpha");
            R.Genre(db, 5, "Drama", 11);
        });
        var first = await Shown(signedIn);
        first.ChooseSortCommand.Execute(LibrarySort.Title);
        first.ChooseSortCommand.Execute(LibrarySort.Title);
        first.GenreId = B.Id(5);

        Assert.Equal("title", new ProfileValues(signedIn).Get("sort.movies"));
        Assert.Equal("true", new ProfileValues(signedIn).Get("sort.movies.reversed"));
        var again = new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Movies));
        Assert.Equal((LibrarySort.Title, true, B.Id(5)), (again.Sort, again.Reversed, again.GenreId));
        var shows = new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Tv));
        Assert.Equal((LibrarySort.RecentlyAdded, (Guid?)null), (shows.Sort, shows.GenreId));
        Assert.Null(new LibraryViewModel(R.SignIn(), new LibraryRoute(LibraryKind.Movies)).GenreId);
    }

    [Fact]
    public void AStoredSortThisBuildDoesNotKnowReadsAsTheDefaultInItsDefaultDirection()
    {
        var signedIn = R.SignIn();
        new ProfileValues(signedIn).Set("sort.movies", "popularity");
        new ProfileValues(signedIn).Set("sort.movies.reversed", "true");
        var library = new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Movies));
        Assert.Equal((LibrarySort.RecentlyAdded, false), (library.Sort, library.Reversed));
        Assert.Contains(library.Sorts, s => s.Sort == LibrarySort.LastWatched);
    }

    [Fact]
    public async Task UnwatchedKeepsWhatIsNotWatchedAndTheCountSaysHowManyOfAll()
    {
        var library = new LibraryViewModel(Seeded(db =>
        {
            R.Movie(db, 11, "Seen");
            R.Movie(db, 12, "Fresh");
            R.Movie(db, 13, "Half");
            R.Show(db, 20, "Done");
            R.Season(db, 21, 20, 1, 22);
            R.State(db, 11, watched: true);
            R.State(db, 13, positionMs: 60_000);
            R.State(db, 22, watched: true);
        }), new LibraryRoute(LibraryKind.Movies))
        { Unwatched = true };
        await library.AppearAsync();

        Assert.Equal(["Half", "Fresh"], Titles(library));
        Assert.Equal("2 of 3 movies", library.CountText);
        Assert.Equal(1, library.FilterCount);
    }

    [Fact]
    public async Task LastWatchedSortsAShowByItsLatestEpisodeWithTheNeverPlayedLast()
    {
        var library = new LibraryViewModel(Seeded(db =>
        {
            R.Show(db, 10, "Early");
            R.Season(db, 11, 10, 1, 12, 13);
            R.Show(db, 20, "Late");
            R.Season(db, 21, 20, 1, 22);
            R.Show(db, 30, "Never");
            R.State(db, 12, watched: true, lastPlayed: 1_000);
            R.State(db, 13, positionMs: 5, lastPlayed: 2_000);
            R.State(db, 22, watched: true, lastPlayed: 3_000);
        }), new LibraryRoute(LibraryKind.Tv));
        library.ChooseSortCommand.Execute(LibrarySort.LastWatched);
        await library.AppearAsync();
        Assert.Equal(["Late", "Early", "Never"], Titles(library));
    }

    [Fact]
    public async Task ForAndGenreNarrowTheList()
    {
        var library = await Shown(Seeded(db =>
        {
            R.Movie(db, 11, "Kidflick", audience: "kids");
            R.Movie(db, 12, "Grownup");
            R.Movie(db, 13, "Family", audience: "everyone");
            R.Genre(db, 7, "Drama", 11, 13);
            R.Genre(db, 5, "Comedy", 11, 12);
        }));
        Assert.Equal(["Comedy", "Drama"], library.Genres.Select(g => g.Name));
        Assert.True(library.OffersAudience);

        library.For = Audience.Kids;
        library.GenreId = B.Id(7);
        await B.Until(() => Titles(library).SequenceEqual(["Kidflick"]));
        Assert.Equal("Drama · Kids", library.FilterSummary);
        Assert.Equal(("Genre: Drama", "For: Kids"), (library.GenreLabel, library.ForLabel));
        Assert.Equal((2, "1 of 3 movies"), (library.FilterCount, library.CountText));

        library.ClearFiltersCommand.Execute(null);
        Assert.Equal((0, "None"), (library.FilterCount, library.FilterSummary));
        Assert.Equal(("Genre", "For"), (library.GenreLabel, library.ForLabel));
    }

    [Fact]
    public async Task HidingKidsContentHoldsKidsTitlesForTheKidsPickAlone()
    {
        var library = await Shown(Seeded(db =>
        {
            R.Movie(db, 11, "Kidflick", audience: "kids");
            R.Movie(db, 12, "Grownup");
        }, hideKids: true));
        Assert.Equal(["Grownup"], Titles(library));
        Assert.Equal("1 movie", library.CountText);

        library.For = Audience.Kids;
        await B.Until(() => Titles(library).SequenceEqual(["Kidflick"]));
        Assert.Equal("1 of 2 movies", library.CountText);
    }

    [Fact]
    public async Task FavoritesOnlyKeepsTheStarredTitlesAndFollowsTheStars()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 11, "Plain");
            R.Movie(db, 12, "Kept");
            R.Favorite(db, 12);
        });
        var library = new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Movies)) { FavoritesOnly = true };
        await library.AppearAsync();
        Assert.Equal(["Kept"], Titles(library));

        await R.Write(signedIn, db => R.Favorite(db, 11), ("favorite", [Admin, B.Id(11)]));
        await B.Until(() => Titles(library).SequenceEqual(["Kept", "Plain"]));
    }

    [Fact]
    public async Task AKidProfileIsNotOfferedFor()
    {
        var library = await Shown(Seeded(db => R.Movie(db, 11, "Kidflick", audience: "kids", rating: "G"), kid: true));
        Assert.False(library.OffersAudience);
        Assert.Equal(["Kidflick"], Titles(library));
    }

    [Fact]
    public async Task ALibraryChangeReadsTheCatalogAgain()
    {
        var signedIn = Seeded(db => R.Movie(db, 11, "Alpha"));
        var library = await Shown(signedIn);

        await R.Write(signedIn, db => R.Movie(db, 12, "Bravo"), ("item", [B.Id(12)]));
        await B.Until(() => Titles(library).SequenceEqual(["Bravo", "Alpha"]));
    }

    [Fact]
    public async Task AWatchChangeMarksTheTitlesItNamesInPlace()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 11, "Alpha");
            R.Show(db, 20, "Show");
            R.Season(db, 21, 20, 1, 22);
        });
        var library = await Shown(signedIn);
        Assert.All(library.Items, c => Assert.Equal(Core.Format.WatchSteps.Unwatched, c.WatchStep));

        await R.Write(signedIn, db =>
        {
            R.State(db, 11, watched: true);
            R.State(db, 22, watched: true);
        }, ("watch_state", [Admin, B.Id(11)]), ("watch_state", [Admin, B.Id(22)]));
        await B.Until(() => library.Items.All(c => c.WatchStep == Core.Format.WatchSteps.Watched));
    }

    [Fact]
    public async Task WhileWatchingFiltersTheListAChangeNamingNoneOfItWaitsForThePace()
    {
        var time = new ManualTime();
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 11, "Alpha");
            R.Movie(db, 12, "Bravo");
        }, time: time);
        var library = new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Movies)) { Unwatched = true };
        await library.AppearAsync();

        // A title the list shows reads at once.
        await R.Write(signedIn, db => R.State(db, 11, watched: true), ("watch_state", [Admin, B.Id(11)]));
        await B.Until(() => Titles(library).SequenceEqual(["Bravo"]));

        // One it no longer shows waits a minute from the last read.
        await R.Write(signedIn, db => R.State(db, 11), ("watch_state", [Admin, B.Id(11)]));
        await B.Until(() => time.HasTimerAt(WatchPacer.Pace));
        Assert.Equal(["Bravo"], Titles(library));
        time.Advance(WatchPacer.Pace);
        await B.Until(() => Titles(library).SequenceEqual(["Bravo", "Alpha"]));
    }
}
