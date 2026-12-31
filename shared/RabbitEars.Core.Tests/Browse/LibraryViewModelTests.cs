using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Settings;

namespace RabbitEars.Core.Tests.Browse;

public class LibraryViewModelTests
{
    private static readonly string[] Filters = ["watch-state-filters"];

    private static FakeServer Server(params string[] items)
    {
        var all = items.ToList();
        return new FakeServer()
            .Json("GET", "/profiles/{id}/watch-state", B.Page([]))
            .Json("GET", "/profiles/{id}/show-progress", B.Page([]))
            .Json("GET", "/genres", B.Page([]))
            .On("GET", "/items", sent =>
        {
            var limit = int.Parse(B.Query(sent, "limit"));
            var offset = int.TryParse(B.Query(sent, "offset"), out var o) ? o : 0;
            var page = all.Skip(offset).Take(limit).ToList();
            return FakeServer.Answer(200, B.Page(page, offset + limit < all.Count ? offset + limit : null));
        });
    }

    private static LibraryViewModel Library(FakeServer server, LibraryKind kind = LibraryKind.Movies, string[]? features = null, SignedInHook? hook = null)
    {
        var signedIn = B.SignIn(server, features);
        hook?.Invoke(signedIn);
        return new LibraryViewModel(signedIn, new LibraryRoute(kind));
    }

    private delegate void SignedInHook(RabbitEars.Core.Session.SignedIn signedIn);

    private static string[] Titles(LibraryViewModel library) => library.Items.Select(c => c.Title).ToArray();

    [Fact]
    public async Task ReadsPagesInTheServersRecentlyAddedOrderAndMoreOnDemand()
    {
        var server = Server(Enumerable.Range(1, 130).Select(i => B.Movie(100 + i, $"Movie {i}")).ToArray());
        var library = Library(server);
        await library.AppearAsync();

        Assert.Equal(60, library.Items.Count);
        Assert.True(library.HasMore);
        var first = server.Requests.First(r => r.Path == "/items");
        Assert.Equal("movie", B.Query(first, "kind"));
        Assert.Equal("added", B.Query(first, "sort"));
        Assert.Equal("0", B.Query(first, "offset"));

        await library.LoadMoreAsync();
        await library.LoadMoreAsync();
        Assert.Equal(130, library.Items.Count);
        Assert.False(library.HasMore);
        Assert.Equal("60", B.Query(server.Requests.Where(r => r.Path == "/items").ElementAt(1), "offset"));
    }

    [Fact]
    public async Task TheTvLibraryAsksForShowsAndNamesItself()
    {
        var server = Server(B.Show(10, "Alpha"));
        var library = Library(server, LibraryKind.Tv);
        await library.AppearAsync();
        Assert.Equal("TV", library.Title);
        Assert.Equal("show", B.Query(server.Requests.First(r => r.Path == "/items"), "kind"));
        Assert.Equal(["Alpha"], Titles(library));
    }

    [Fact]
    public void OnlyTheMoviesLibraryOffersCollections()
    {
        Assert.True(Library(Server()).OffersCollections);
        Assert.False(Library(Server(), LibraryKind.Tv).OffersCollections);
    }

    [Fact]
    public async Task TitleSortLeavesTheOrderToTheServerAndReversingReadsEverything()
    {
        var server = Server(B.Movie(11, "Alpha"), B.Movie(12, "Bravo"), B.Movie(13, "Charlie"));
        var library = Library(server);
        await library.AppearAsync();

        library.ChooseSortCommand.Execute(LibrarySort.Title);
        await B.Until(() => server.Requests.Any(r => B.Query(r, "sort") == "title"));
        Assert.False(library.Reversed);

        library.ChooseSortCommand.Execute(LibrarySort.Title);
        await B.Until(() => library.Reversed && Titles(library).FirstOrDefault() == "Charlie");
        Assert.Equal(["Charlie", "Bravo", "Alpha"], Titles(library));
        Assert.Equal("200", B.Query(server.Requests.Last(r => r.Path == "/items"), "limit"));
    }

    [Fact]
    public async Task ReleasedSortsNewestYearFirstWithUndatedLast()
    {
        var server = Server(B.Movie(11, "Old", 1999), B.Movie(12, "Undated"), B.Movie(13, "New", 2024));
        var library = Library(server);
        library.ChooseSortCommand.Execute(LibrarySort.Released);
        await library.AppearAsync();
        await B.Until(() => library.Items.Count == 3);
        Assert.Equal(["New", "Old", "Undated"], Titles(library));
    }

    [Fact]
    public async Task SortAndDirectionAreKeptPerProfileAndFiltersAreNot()
    {
        var server = Server(B.Movie(11, "Alpha"));
        var signedIn = B.SignIn(server);
        var first = new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Movies));
        first.ChooseSortCommand.Execute(LibrarySort.Title);
        first.ChooseSortCommand.Execute(LibrarySort.Title);
        first.GenreId = B.Id(5);

        Assert.Equal("title", new ProfileValues(signedIn).Get("sort.movies"));
        Assert.Equal("true", new ProfileValues(signedIn).Get("sort.movies.reversed"));
        Assert.Null(new ProfileValues(signedIn).Get("sort.shows"));

        var again = new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Movies));
        Assert.Equal(LibrarySort.Title, again.Sort);
        Assert.True(again.Reversed);
        Assert.Null(again.GenreId);
        Assert.Equal(LibrarySort.RecentlyAdded, new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Tv)).Sort);
    }

    [Fact]
    public void AStoredSortTheServerDoesNotOfferReadsAsTheDefaultInItsDefaultDirection()
    {
        var signedIn = B.SignIn(Server());
        new ProfileValues(signedIn).Set("sort.movies", "lastWatched");
        new ProfileValues(signedIn).Set("sort.movies.reversed", "true");
        var library = new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Movies));
        Assert.Equal(LibrarySort.RecentlyAdded, library.Sort);
        Assert.False(library.Reversed);
        Assert.DoesNotContain(library.Sorts, s => s.Sort == LibrarySort.LastWatched);
        Assert.False(library.OffersUnwatched);
    }

    [Fact]
    public async Task UnwatchedKeepsWhatIsNotWatchedAndAsksOnlyForTheShownTitles()
    {
        var server = Server(B.Movie(11, "Seen"), B.Movie(12, "Fresh"), B.Movie(13, "Half"))
            .Json("GET", "/profiles/{id}/watch-state", B.Page([B.State(11, watched: true), B.State(13, positionMs: 60_000)]));
        var library = Library(server, features: Filters);
        library.Unwatched = true;
        await library.AppearAsync();

        Assert.Equal(["Fresh", "Half"], Titles(library));
        Assert.Contains(B.Id(11).ToString(), B.Query(server.Requests.Last(r => r.Path.EndsWith("/watch-state", StringComparison.Ordinal)), "itemIds"));
        Assert.Equal(1, library.FilterCount);
    }

    [Fact]
    public async Task ForAndGenreNarrowTheList()
    {
        var server = Server(B.Movie(11, "Kidflick", audience: "kids"), B.Movie(12, "Grownup"), B.Movie(13, "Family", audience: "everyone"))
            .Json("GET", "/genres", B.Page([$$"""{"id":"{{B.Id(5)}}","name":"Comedy"}""", $$"""{"id":"{{B.Id(6)}}","name":"comedy"}""", $$"""{"id":"{{B.Id(7)}}","name":"Drama"}"""]));
        var library = Library(server);
        await library.AppearAsync();
        Assert.Equal(["Comedy", "Drama"], library.Genres.Select(g => g.Name));
        Assert.True(library.OffersAudience);

        library.For = Audience.Kids;
        library.GenreId = B.Id(7);
        await B.Until(() => B.Query(server.Requests.Last(r => r.Path == "/items"), "genreId") == B.Id(7).ToString());
        await B.Until(() => Titles(library).SequenceEqual(["Kidflick"]));
        Assert.Equal("Drama · Kids", library.FilterSummary);
        Assert.Equal(2, library.FilterCount);

        library.ClearFiltersCommand.Execute(null);
        Assert.Equal(0, library.FilterCount);
        Assert.Equal("None", library.FilterSummary);
    }

    [Fact]
    public async Task AKidProfileIsNotOfferedFor()
    {
        var library = new LibraryViewModel(B.SignIn(Server(), kind: AccountKind.Kid), new LibraryRoute(LibraryKind.Movies));
        await library.AppearAsync();
        Assert.False(library.OffersAudience);
    }

    [Fact]
    public async Task FavoritesOnlyReadsTheFavoritedTitlesByIdAndLeavesOutGoneOnes()
    {
        var server = Server()
            .Json("GET", "/profiles/{id}/favorites", B.Page([$$"""{"itemId":"{{B.Id(12)}}","kind":"movie"}""", $$"""{"itemId":"{{B.Id(13)}}","kind":"movie"}"""]))
            .Json("GET", $"/items/{B.Id(12)}", B.Movie(12, "Kept"));
        var library = Library(server);
        library.FavoritesOnly = true;
        await library.AppearAsync();
        Assert.Equal(["Kept"], Titles(library));
        Assert.Equal("movie", B.Query(server.Requests.First(r => r.Path.EndsWith("/favorites", StringComparison.Ordinal)), "kind"));
    }

    [Fact]
    public async Task ARecentlyAddedFailureShowsTheError()
    {
        var library = Library(new FakeServer().On("GET", "/items", _ => FakeServer.Refusal(500, "internal", "Down.")));
        await library.AppearAsync();
        Assert.Equal("Down.", library.Error);
    }

    [Theory]
    [MemberData(nameof(ContractReadTests.Sets), MemberType = typeof(ContractReadTests))]
    public async Task RecordedLibraryReads(string set)
    {
        var library = new LibraryViewModel(B.SignIn(Contract.Server(set)), new LibraryRoute(LibraryKind.Movies));
        await library.AppearAsync();
        Assert.Null(library.Error);
        Assert.NotEmpty(library.Items);
    }

    [Fact]
    public async Task ABurstOfEventsDuringAReloadReadsOnceMoreNotOncePerEvent()
    {
        var gate = new TaskCompletionSource();
        var server = Server(B.Movie(11, "Alpha"));
        server.OnAsync("GET", "/items", async _ =>
        {
            await gate.Task;
            return FakeServer.Answer(200, B.Page([B.Movie(11, "Alpha")]));
        });
        var signedIn = B.SignIn(server);
        var library = new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Movies));
        gate.SetResult();
        await library.AppearAsync();
        var before = server.Sent("GET", "/items").Count;

        gate = new TaskCompletionSource();
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Library });
        await B.Until(() => server.Sent("GET", "/items").Count == before + 1);
        for (var i = 0; i < 20; i++) signedIn.Live.Dispatch(new Event { Kind = EventKind.Library });
        gate.SetResult();
        await B.Until(() => server.Sent("GET", "/items").Count >= before + 2);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Equal(before + 2, server.Sent("GET", "/items").Count);
    }
}
