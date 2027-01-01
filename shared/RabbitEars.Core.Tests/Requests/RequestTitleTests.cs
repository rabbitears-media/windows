using RabbitEars.Api.Models;
using RabbitEars.Core.Requests;
using RabbitEars.Core.Session;
using RabbitEars.Core.Tests.Browse;
using RabbitEars.Core.Tests.Session;

namespace RabbitEars.Core.Tests.Requests;

public class RequestTitleTests
{
    private static FakeServer Server(string route, string details) => new FakeServer().Json("GET", route, details);

    private static Task<RequestTitleViewModel> Open(FakeServer server, TitleKind kind = TitleKind.Movie, long tmdb = 1, SignedIn? signedIn = null) =>
        Q.Shown(new RequestTitleViewModel(signedIn ?? Q.SignIn(server), new RequestTitleRoute(kind, tmdb)));

    private static IEnumerable<string> Picked(PickList list) => list.Rows.Where(r => r.Checked && r.Enabled).Select(r => r.Name);

    // A movie.

    [Fact]
    public async Task AMoviePageShowsItsFactsAndRequestLeads()
    {
        var page = await Open(Server("/discover/movies/1", Q.Details(1)));

        Assert.Equal(("Title 1 (2026)", "2h 4m · Drama, Mystery · Released Nov 21, 2026", "A keeper returns."), (page.Heading, page.Meta, page.Overview));
        Assert.True(page.ShowsAsk);
        Assert.Null(page.StateLabel);
        Assert.False(page.ShowsParts);
        Assert.True(page.IsMovie);
    }

    [Fact]
    public async Task RequestSendsTheMovieAndPutsItsStateInPlaceOfRequest()
    {
        var server = Server("/discover/movies/1", Q.Details(1)).Json("POST", "/requests", Q.Made(1), 201);
        var page = await Open(server);

        await page.RequestCommand.ExecuteAsync(null);

        Assert.Equal("""{"kind":"movie","tmdbId":1}""", Assert.Single(server.Sent("POST", "/requests")).Body);
        Assert.Equal(("Requested", false), (page.StateLabel, page.ShowsAsk));
        Assert.Null(page.RequestError);
    }

    [Fact]
    public async Task ADoublePressSendsOnceAndOfflineSendsNothing()
    {
        var release = new TaskCompletionSource();
        var server = Server("/discover/movies/1", Q.Details(1)).OnAsync("POST", "/requests", async _ =>
        {
            await release.Task;
            return FakeServer.Answer(201, Q.Made(1));
        });
        var page = await Open(server);

        var first = page.RequestAsync();
        var second = page.RequestAsync();
        Assert.False(page.RequestCommand.CanExecute(null));
        release.SetResult();
        await Task.WhenAll(first, second);

        Assert.Single(server.Sent("POST", "/requests"));
    }

    [Fact]
    public async Task ANoLongerOnlineTitleCannotBeRequested()
    {
        var server = Server("/discover/movies/1", Q.Details(1));
        var signedIn = Q.SignIn(server);
        var page = await Open(server, signedIn: signedIn);
        await server.ReachAsync(signedIn, false);

        Assert.False(page.Online);
        Assert.Equal("Needs the server", page.ServerNote);
        Assert.False(page.RequestCommand.CanExecute(null));
        await page.RequestAsync();
        Assert.Empty(server.Sent("POST", "/requests"));
    }

    [Theory]
    [InlineData("available", "This title is already in the library.")]
    [InlineData("request_declined", "This title’s request was declined.")]
    public async Task AConflictSaysWhatItMeansAndReadsThePageAgain(string code, string said)
    {
        var server = Server("/discover/movies/1", Q.Details(1)).On("POST", "/requests", _ => FakeServer.Refusal(409, code, "conflict"));
        var page = await Open(server);

        await page.RequestCommand.ExecuteAsync(null);

        Assert.Equal(said, page.RequestError);
        Assert.True(page.ShowsAsk);
        await Kit.Until(() => server.Sent("GET", "/discover/movies/1").Count == 2);
    }

    [Fact]
    public async Task ADeclinedMovieShowsItsStatusAndReasonAndNoRequest()
    {
        var server = Server("/discover/movies/1", Q.Details(1, extra: Q.Asked("declined"))).Json("GET", "/requests/{id}", Q.Made(1, status: "declined", extra: Q.Text("reason", "Better edition soon.")));
        var page = await Open(server);

        Assert.Equal(("Declined", "Better edition soon.", false), (page.StateLabel, page.Reason, page.ShowsAsk));
        Assert.Equal($"/requests/{Q.Id(1)}", Assert.Single(server.Sent("GET", "/requests/{id}")).Path);
    }

    [Fact]
    public async Task AReasonTheCallerMayNotReadLeavesThePageWithoutIt()
    {
        var server = Server("/discover/movies/1", Q.Details(1, extra: Q.Asked("failed"))).On("GET", "/requests/{id}", _ => FakeServer.Refusal(403, "forbidden", "No."));
        var page = await Open(server);

        Assert.Equal(("Failed", null), (page.StateLabel, page.Reason));
        Assert.Null(page.Error);
    }

    [Fact]
    public async Task AMovieThatLeftTheLibraryAfterItWasAvailableCanBeAskedForAgain()
    {
        var page = await Open(Server("/discover/movies/1", Q.Details(1, extra: Q.Asked("available"))));

        Assert.True(page.ShowsAsk);
        Assert.Null(page.StateLabel);
    }

    [Fact]
    public async Task ATitleInTheLibraryLeadsToItsPageWhenTheReplicaHoldsItElseReadsAvailableWithNoLink()
    {
        var server = Server("/discover/movies/1", Q.Details(1, extra: Q.Held(10)));
        var signedIn = Q.SignIn(server);
        var routes = B.Navigated(signedIn);

        var missing = await Open(server, signedIn: signedIn);
        Assert.Equal(("Available", null, false), (missing.StateLabel, missing.LibraryRoute, missing.ShowsAsk));
        missing.OpenLibraryCommand.Execute(null);
        Assert.Empty(routes);

        await R.Write(signedIn, db => R.Movie(db, 10, "One"));
        await missing.ReloadAsync();
        Assert.Equal(new ItemRoute(B.Id(10)), missing.LibraryRoute);
        missing.OpenLibraryCommand.Execute(null);
        Assert.Equal<Route>([new ItemRoute(B.Id(10))], routes);
    }

    // A movie's collection.

    private static string Saga(bool own = false, int[]? others = null) => Q.Details(1, extra: $$"""
        "collection":{"id":900,"name":"Lantern Collection","parts":[{{Q.Title(1, extra: own ? Q.Asked("pending") : "")}},{{Part(2, others)}},{{Q.Title(3, extra: Q.Held(10))}},{{Part(4, others)}}]}
        """);

    private static string Part(int n, int[]? requested) => Q.Title(n, extra: requested?.Contains(n) == true ? Q.Asked("pending", n) : "");

    [Fact]
    public async Task ACollectionListsItsMoviesWithHeldOnesTickedAndLockedAndThisOneTagged()
    {
        var page = await Open(Server("/discover/movies/1", Saga()));

        Assert.Equal("Lantern Collection", page.CollectionName);
        Assert.Equal(["Title 1", "Title 2", "Title 3", "Title 4"], page.Parts.Rows.Select(r => r.Name));
        Assert.Equal(["This movie", null, null, null], page.Parts.Rows.Select(r => r.Tag));
        Assert.Equal([false, false, true, false], page.Parts.Rows.Select(r => r.Checked));
        Assert.Equal([true, true, false, true], page.Parts.Rows.Select(r => r.Enabled));
        Assert.Equal("Available", page.Parts.Rows[2].StateLabel);
        Assert.Equal(("Nothing selected", false, true, 3), (page.Parts.Summary, page.Parts.CanSelectNone, page.Parts.CanSelectAll, page.Parts.Open));
        Assert.False(page.RequestPartsCommand.CanExecute(null));
    }

    [Fact]
    public async Task SelectAllPicksEveryOpenMovieAndNoneClearsThemLeavingHeldOnesAlone()
    {
        var page = await Open(Server("/discover/movies/1", Saga()));

        page.Parts.SelectAllCommand.Execute(null);
        Assert.Equal(["Title 1", "Title 2", "Title 4"], Picked(page.Parts));
        Assert.True(page.Parts.Rows[2].Checked);
        Assert.Equal(("3 movies selected", true, false), (page.Parts.Summary, page.Parts.CanSelectNone, page.Parts.CanSelectAll));
        Assert.True(page.RequestPartsCommand.CanExecute(null));

        page.Parts.SelectNoneCommand.Execute(null);
        Assert.Empty(Picked(page.Parts));
        Assert.True(page.Parts.Rows[2].Checked);
        Assert.Equal(("Nothing selected", false, true), (page.Parts.Summary, page.Parts.CanSelectNone, page.Parts.CanSelectAll));
    }

    [Fact]
    public async Task EachPickedMovieIsRequestedInTurnAndItsRowLocksAtOnce()
    {
        var server = Server("/discover/movies/1", Saga()).On("POST", "/requests", s => FakeServer.Answer(201, Q.Made(Q.Body(s).GetProperty("tmdbId").GetInt32())));
        var page = await Open(server);
        page.Parts.Rows[1].Checked = true;
        page.Parts.Rows[3].Checked = true;
        Assert.Equal("2 movies selected", page.Parts.Summary);

        await page.RequestPartsCommand.ExecuteAsync(null);

        Assert.Equal([2, 4], server.Sent("POST", "/requests").Select(s => Q.Body(s).GetProperty("tmdbId").GetInt32()));
        Assert.Equal([false, true, true, true], page.Parts.Rows.Select(r => !r.Enabled));
        Assert.Equal("Requested", page.Parts.Rows[1].StateLabel);
        Assert.Equal(("Nothing selected", null), (page.Parts.Summary, page.PartsError));
        Assert.True(page.ShowsAsk);
    }

    [Fact]
    public async Task TheFirstRefusalIsSaidAfterTheRestAreTriedAndTheOnesThatWentThroughShow()
    {
        var made = new HashSet<int>();
        var server = new FakeServer()
            .On("GET", "/discover/movies/1", _ => FakeServer.Answer(200, Saga(own: made.Contains(1), others: [.. made])))
            .On("POST", "/requests", s =>
            {
                var id = Q.Body(s).GetProperty("tmdbId").GetInt32();
                if (id == 2) return FakeServer.Refusal(409, "request_declined", "no");
                made.Add(id);
                return FakeServer.Answer(201, Q.Made(id));
            });
        var page = await Open(server);
        page.Parts.SelectAllCommand.Execute(null);

        await page.RequestPartsCommand.ExecuteAsync(null);

        Assert.Equal(3, server.Sent("POST", "/requests").Count);
        Assert.Equal("This title’s request was declined.", page.PartsError);
        await Kit.Until(() => server.Sent("GET", "/discover/movies/1").Count == 2);
        Assert.Equal(["Requested", null, "Available", "Requested"], page.Parts.Rows.Select(r => r.StateLabel));
    }

    [Fact]
    public async Task TheLeadRequestLocksThisMoviesRowAlone()
    {
        var server = Server("/discover/movies/1", Saga()).Json("POST", "/requests", Q.Made(1), 201);
        var page = await Open(server);

        await page.RequestCommand.ExecuteAsync(null);

        Assert.Equal([true, false, true, false], page.Parts.Rows.Select(r => !r.Enabled));
        Assert.Equal("Requested", page.Parts.Rows[0].StateLabel);
    }

    [Fact]
    public async Task APageReadAgainKeepsItsRowsAndThePicksMade()
    {
        var server = Server("/discover/movies/1", Saga());
        var signedIn = Q.SignIn(server);
        var page = await Open(server, signedIn: signedIn);
        var row = page.Parts.Rows[1];
        row.Checked = true;

        Q.Heard(signedIn, "approved");
        await Kit.Until(() => server.Sent("GET", "/discover/movies/1").Count == 2);

        Assert.Same(row, page.Parts.Rows[1]);
        Assert.True(row.Checked);
        Assert.Equal("1 movie selected", page.Parts.Summary);
    }

    // A show.

    private static string Show(string extra = "") =>
        Q.Details(5, "show", extra, $"{Q.Season(1, available: true)},{Q.Season(2, requested: true)},{Q.Season(3)},{Q.Season(4)}");

    [Fact]
    public async Task AShowsSeasonsAreAChecklistWithHeldOnesLockedAndLabeledAndRequestOffUntilOneIsPicked()
    {
        var page = await Open(Server("/discover/shows/5", Show(Q.Asked("pending"))), TitleKind.Show, 5);

        Assert.Equal("2h 4m · 4 seasons · Drama, Mystery", page.Meta);
        Assert.Equal(["Season 1", "Season 2", "Season 3", "Season 4"], page.Seasons.Rows.Select(r => r.Name));
        Assert.Equal(["8 episodes · 2021", "8 episodes · 2022", "8 episodes · 2023", "8 episodes · 2024"], page.Seasons.Rows.Select(r => r.Detail));
        Assert.Equal([true, true, false, false], page.Seasons.Rows.Select(r => r.Checked));
        Assert.Equal([false, false, true, true], page.Seasons.Rows.Select(r => r.Enabled));
        Assert.Equal(["Available", "Requested", null, null], page.Seasons.Rows.Select(r => r.StateLabel));
        Assert.Equal(("Nothing new to request", true, false, null), (page.Seasons.Summary, page.Seasons.CanSelectAll, page.Seasons.CanSelectNone, page.StateLabel));
        Assert.False(page.ShowsAsk);
        Assert.True(page.SeasonsOpen);
        Assert.False(page.RequestSeasonsCommand.CanExecute(null));
    }

    [Fact]
    public async Task OnlyTheNewSeasonsPickedAreSentAndTheyLockOnceTheServerTakesThem()
    {
        var server = Server("/discover/shows/5", Show(Q.Asked("pending"))).Json("POST", "/requests", Q.Made(5, "show", seasons: """{"number":2},{"number":3},{"number":4}"""), 201);
        var page = await Open(server, TitleKind.Show, 5);

        page.Seasons.SelectAllCommand.Execute(null);
        Assert.Equal(("2 seasons selected", true), (page.Seasons.Summary, page.RequestSeasonsCommand.CanExecute(null)));
        page.Seasons.Rows[3].Checked = false;
        await page.RequestSeasonsCommand.ExecuteAsync(null);

        var body = Q.Body(Assert.Single(server.Sent("POST", "/requests")));
        Assert.Equal(("show", 5), (body.GetProperty("kind").GetString(), body.GetProperty("tmdbId").GetInt32()));
        Assert.Equal([3], body.GetProperty("seasons").EnumerateArray().Select(x => x.GetInt32()));
        Assert.Equal([false, false, false, false], page.Seasons.Rows.Select(r => r.Enabled));
        Assert.Equal(("Nothing new to request", false), (page.Seasons.Summary, page.RequestSeasonsCommand.CanExecute(null)));
    }

    [Fact]
    public async Task ADeclinedShowClosesItsSeasonsAndOffersNoRequest()
    {
        var server = Server("/discover/shows/5", Show(Q.Asked("declined"))).Json("GET", "/requests/{id}", Q.Made(5, "show", "declined", extra: Q.Text("reason", "No.")));
        var page = await Open(server, TitleKind.Show, 5);

        Assert.Equal(("Declined", "No.", false), (page.StateLabel, page.Reason, page.SeasonsOpen));
        Assert.Equal([false, false, false, false], page.Seasons.Rows.Select(r => r.Enabled));
    }

    [Fact]
    public async Task AShowsConflictSaysWhatItMeans()
    {
        var server = Server("/discover/shows/5", Show()).On("POST", "/requests", _ => FakeServer.Refusal(409, "request_declined", "conflict"));
        var page = await Open(server, TitleKind.Show, 5);
        page.Seasons.Rows[2].Checked = true;

        await page.RequestSeasonsCommand.ExecuteAsync(null);

        Assert.Equal("This title’s request was declined.", page.RequestError);
    }

    // Unknown values and the unlisted.

    [Fact]
    public async Task ASeasonOrStatusThisBuildDoesNotKnowNeverFailsThePage()
    {
        var server = Server("/discover/shows/5", Q.Details(5, "show", Q.Asked("someday"), $"{Q.Season(1)},{{\"name\":\"no number\"}}"));
        var page = await Open(server, TitleKind.Show, 5);

        Assert.Null(page.Error);
        Assert.Equal(["Season 1"], page.Seasons.Rows.Select(r => r.Name));
        Assert.Null(page.StateLabel);
    }
}
