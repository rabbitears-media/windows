using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Requests;
using RabbitEars.Core.Server;
using RabbitEars.Core.Tests.Browse;
using RabbitEars.Core.Tests.Session;

namespace RabbitEars.Core.Tests.Requests;

public class RequestsBrowseTests
{
    private static readonly string[] Feeds = ["trending", "popular_movies", "popular_shows", "upcoming_movies", "upcoming_shows"];

    private static FakeServer Server(string rows) => new FakeServer().Json("GET", "/discover", rows);

    [Fact]
    public async Task TheRowsComeInTheServersOrderUnderTheirLabelsWithEmptyOnesLeftOutAndUnknownOnesByTheirId()
    {
        var server = Server(Q.Rows(("trending", [Q.Title(1)]), ("popular_movies", []), ("popular_shows", [Q.Title(2, "show")]), ("surprise", [Q.Title(3)])));
        var browse = await Q.Shown(new RequestsBrowseViewModel(Q.SignIn(server)));

        Assert.Equal(["Trending", "Popular shows", "surprise"], browse.Sections.Select(s => s.Title));
        var card = browse.Sections[0].Cards.Single();
        Assert.Equal(("Title 1", "Movie · 2026", new RequestTitleRoute(TitleKind.Movie, 1)), (card.Title, card.Subtitle, card.Route));
        Assert.Equal("TV · 2026", browse.Sections[1].Cards.Single().Subtitle);
        Assert.Null(card.Badge);
    }

    [Theory]
    [InlineData("pending", "Requested", "#F2B33D")]
    [InlineData("approved", "Approved", "#F2F2F7")]
    [InlineData("processing", "Processing", "#64A8FF")]
    [InlineData("failed", "Failed", "#FF6B6B")]
    [InlineData("declined", "Declined", "#98989D")]
    [InlineData("available", "Available", "#5BD47A")]
    public async Task ARequestedTitleCarriesItsStatusBadge(string status, string label, string color)
    {
        var server = Server(Q.Rows(("trending", [Q.Title(1, extra: Q.Asked(status))])));
        var browse = await Q.Shown(new RequestsBrowseViewModel(Q.SignIn(server)));

        Assert.Equal(new CardBadge(label, color), browse.Sections[0].Cards.Single().Badge);
    }

    [Fact]
    public async Task AStatusThisBuildDoesNotKnowLeavesTheTileWithoutABadgeAndTheRowsStanding()
    {
        var server = Server(Q.Rows(("trending", [Q.Title(1, extra: Q.Asked("someday")), Q.Title(2, "someday"), Q.Title(3)])));
        var browse = await Q.Shown(new RequestsBrowseViewModel(Q.SignIn(server)));

        Assert.Equal(["Title 1", "Title 3"], browse.Sections.Single().Cards.Select(c => c.Title));
        Assert.Null(browse.Sections.Single().Cards[0].Badge);
    }

    [Fact]
    public async Task ATitleInTheLibraryOpensItsPageOnceTheReplicaHoldsItElseItsPageInRequestsReadingAvailable()
    {
        var server = Server(Q.Rows(("trending", [Q.Title(1, extra: Q.Held(10)), Q.Title(2, extra: Q.Held(11))])));
        var signedIn = Q.SignIn(server);
        await R.Write(signedIn, db => R.Movie(db, 10, "One"));
        var browse = await Q.Shown(new RequestsBrowseViewModel(signedIn));

        var cards = browse.Sections.Single().Cards;
        Assert.Equal(new ItemRoute(B.Id(10)), cards[0].Route);
        Assert.Equal(new RequestTitleRoute(TitleKind.Movie, 2), cards[1].Route);
        Assert.All(cards, c => Assert.Equal("Available", c.Badge!.Label));
    }

    [Fact]
    public async Task SearchWaitsOutTheDebounceThenGroupsMoviesBeforeTvAndNamesNothingFound()
    {
        var time = new ManualTime();
        var server = Server(Q.Rows(("trending", [Q.Title(1)])))
            .On("GET", "/discover/search", s => FakeServer.Answer(200, B.Query(s, "q") == "lan" ? Q.Found(Q.Title(5, "show"), Q.Title(6)) : Q.Found()));
        var browse = await Q.Shown(new RequestsBrowseViewModel(Q.SignIn(server, time: time)));

        browse.Query = " lan ";
        await Task.Delay(50, Kit.Cancel);
        Assert.Empty(server.Sent("GET", "/discover/search"));
        time.Advance(SearchViewModel.Debounce);
        await Kit.Until(() => browse.Sections.Select(s => s.Title).SequenceEqual(["Movies", "TV"]));
        Assert.Equal("lan", B.Query(Assert.Single(server.Sent("GET", "/discover/search")), "q"));
        Assert.Equal(["Title 6"], browse.Sections[0].Cards.Select(c => c.Title));
        Assert.Null(browse.NoResultsText);

        browse.Query = "zzz";
        time.Advance(SearchViewModel.Debounce);
        await Kit.Until(() => browse.NoResultsText == "Nothing matches “zzz”.");
        Assert.Empty(browse.Sections);

        browse.Query = "";
        await Kit.Until(() => browse.Sections.Select(s => s.Title).SequenceEqual(["Trending"]));
        Assert.Null(browse.NoResultsText);
    }

    [Fact]
    public async Task AnAnswerToAnOlderTextNeverReplacesANewerOne()
    {
        var time = new ManualTime();
        var slow = new TaskCompletionSource<string>();
        var server = Server(Q.Rows())
            .OnAsync("GET", "/discover/search", async s => FakeServer.Answer(200, B.Query(s, "q") == "old" ? await slow.Task : Q.Found(Q.Title(2))));
        var browse = await Q.Shown(new RequestsBrowseViewModel(Q.SignIn(server, time: time)));

        browse.Query = "old";
        time.Advance(SearchViewModel.Debounce);
        await Kit.Until(() => server.Sent("GET", "/discover/search").Count == 1);
        browse.Query = "new";
        time.Advance(SearchViewModel.Debounce);
        await Kit.Until(() => browse.Sections.Count == 1);
        slow.SetResult(Q.Found(Q.Title(1)));
        await Task.Delay(100, Kit.Cancel);

        Assert.Equal(["Title 2"], browse.Sections.Single().Cards.Select(c => c.Title));
        Assert.False(browse.IsSearching);
    }

    [Fact]
    public async Task ASlowReadOfTheRowsNeverReplacesTheResultsOfASearchMadeAfterIt()
    {
        var time = new ManualTime();
        var slow = new TaskCompletionSource<string>();
        var held = false;
        var server = new FakeServer()
            .OnAsync("GET", "/discover", async _ => FakeServer.Answer(200, held ? await slow.Task : Q.Rows(("trending", [Q.Title(1)]))))
            .Json("GET", "/discover/search", Q.Found(Q.Title(2)));
        var signedIn = Q.SignIn(server, time: time);
        var browse = await Q.Shown(new RequestsBrowseViewModel(signedIn));

        held = true;
        Q.Heard(signedIn);
        await Kit.Until(() => server.Sent("GET", "/discover").Count == 2);
        browse.Query = "lan";
        time.Advance(SearchViewModel.Debounce);
        await Kit.Until(() => browse.Sections.Select(s => s.Title).SequenceEqual(["Movies"]));
        slow.SetResult(Q.Rows(("trending", [Q.Title(1)])));
        await Task.Delay(100, Kit.Cancel);

        Assert.Equal(["Movies"], browse.Sections.Select(s => s.Title));
    }

    [Theory]
    [InlineData("upstream_unavailable", 503, "Search is unavailable right now. Try again in a moment.")]
    [InlineData("internal", 500, "Broken.")]
    public async Task AFailedSearchSaysSoAndTheNextTextSearchesAgain(string code, int status, string said)
    {
        var time = new ManualTime();
        var failing = true;
        var server = Server(Q.Rows(("trending", [Q.Title(1)])))
            .On("GET", "/discover/search", _ => failing ? FakeServer.Refusal(status, code, "Broken.") : FakeServer.Answer(200, Q.Found(Q.Title(2))));
        var browse = await Q.Shown(new RequestsBrowseViewModel(Q.SignIn(server, time: time)));

        browse.Query = "lan";
        time.Advance(SearchViewModel.Debounce);
        await Kit.Until(() => browse.SearchError is not null);
        Assert.Equal(said, browse.SearchError);
        Assert.Null(browse.Error);

        failing = false;
        browse.Query = "lans";
        time.Advance(SearchViewModel.Debounce);
        await Kit.Until(() => browse.SearchError is null && browse.Sections.Count == 1);
    }

    [Fact]
    public async Task ARequestEventReadsTheRowsAgainWhileShownWithoutASpinnerAndNotWhileHiddenUntilTheNextVisit()
    {
        var status = "pending";
        var server = new FakeServer().On("GET", "/discover", _ => FakeServer.Answer(200, Q.Rows(("trending", [Q.Title(1, extra: Q.Asked(status))]))));
        var signedIn = Q.SignIn(server);
        var browse = await Q.Shown(new RequestsBrowseViewModel(signedIn));
        var row = browse.Sections.Single();
        Assert.Equal("Requested", row.Cards.Single().Badge!.Label);
        var spun = false;
        browse.PropertyChanged += (_, e) => spun |= e.PropertyName == nameof(ScreenViewModel.IsLoading) && browse.IsLoading;

        status = "approved";
        Q.Heard(signedIn, "withdrawn");
        await Kit.Until(() => browse.Sections.Single().Cards.Single().Badge!.Label == "Approved");
        Assert.False(spun);

        browse.Disappear();
        var reads = server.Sent("GET", "/discover").Count;
        status = "available";
        Q.Heard(signedIn, "deleted");
        await Task.Delay(50, Kit.Cancel);
        Assert.Equal(reads, server.Sent("GET", "/discover").Count);
        await browse.AppearAsync();
        Assert.Equal("Available", browse.Sections.Single().Cards.Single().Badge!.Label);
    }
}
