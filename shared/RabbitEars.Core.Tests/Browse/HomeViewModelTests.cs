using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Tests.Playback;

namespace RabbitEars.Core.Tests.Browse;

public class HomeViewModelTests
{
    private static string Entry(string item, string? state = null, string? extra = null) =>
        $$"""{"item":{{item}}{{(state is null ? "" : ",\"watchState\":" + state)}}{{(extra is null ? "" : "," + extra)}}}""";

    private static string Home(params string[] rows) => $$"""{"rows":[{{string.Join(",", rows)}}]}""";

    private static string Row(string kind, string entries, string? occasion = null) =>
        $$"""{"kind":"{{kind}}","entries":[{{entries}}]{{(occasion is null ? "" : ",\"occasion\":" + occasion)}}}""";

    private static (FakeServer, HomeViewModel) Screen(string home)
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", home);
        return (server, new HomeViewModel(B.SignIn(server), new HomeRoute()));
    }

    [Fact]
    public async Task ShowsTheHeroAndEachRowInTheServersOrderWithAppleWording()
    {
        var full = Home(
            Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000, edition: 77)) + "," + Entry(B.Movie(11, "Second"), B.State(11, positionMs: 60_000))),
            Row("next_up", Entry(B.Episode(20, 21, 22, 2, "Pilot"))),
            Row("occasion", Entry(B.Movie(30, "Pumpkin")), $$"""{"id":"{{B.Id(500)}}","name":"Halloween","headline":"Spooky season"}"""),
            Row("recently_added", Entry(B.Movie(40, "Fresh"))),
            Row("holograms", Entry(B.Movie(41, "Ignored"))),
            Row("new_videos", """{"video":{"id":"01a2c383-0000-7000-8000-000000000050","title":"A video","channelTitle":"Chan"}}"""));
        var (_, home) = Screen(full);
        await home.AppearAsync();

        Assert.Null(home.Error);
        Assert.Equal("Lantern", home.Hero!.Title);
        Assert.Equal(0.1, home.Hero.Progress!.Value, 3);
        Assert.Equal(B.Id(77), home.Hero.Resume.EditionId);
        Assert.Null(home.Hero.Resume.PositionMs);
        Assert.Equal(["Second"], home.AlsoInProgress.Select(c => c.Title));
        Assert.Equal(["Next up", "Spooky season", "Recently added", "New from your channels"], home.Shelves.Select(s => s.Title));
        var occasion = home.Shelves[1];
        Assert.Equal(new OccasionRoute(B.Id(500)), occasion.SeeAll);
        Assert.Equal("See all Halloween", occasion.SeeAllLabel);
        Assert.False(home.IsEmpty);
    }

    [Fact]
    public async Task ACollectionMovieResumesInItsCollectionAndSaysWhereItIs()
    {
        var entry = Entry(B.Movie(10, "Part Two"), B.State(10, positionMs: 600_000, edition: 77),
            $$""" "collection":{"id":"{{B.Id(600)}}","name":"Saga"},"collectionProgress":{"status":"resuming","index":1,"count":3}""");
        var (_, home) = Screen(Home(Row("continue_watching", entry)));
        await home.AppearAsync();

        Assert.Null(home.Error);
        Assert.Equal("2 of 3 in Saga", home.Hero!.ContainerLine);
        Assert.Equal(B.Id(600), home.Hero.Resume.CollectionId);
        Assert.Equal(B.Id(77), home.Hero.Resume.EditionId);
    }

    [Fact]
    public async Task NothingToShowIsSaidSo()
    {
        var (_, home) = Screen(Home());
        await home.AppearAsync();
        Assert.True(home.IsEmpty);
        Assert.Null(home.Hero);
    }

    [Fact]
    public async Task DismissForgetsThePlaceAndReloadsWithoutThatTitle()
    {
        var withIt = Home(Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000))));
        var reads = 0;
        var server = new FakeServer()
            .On("GET", "/profiles/{id}/home", _ => FakeServer.Answer(200, reads++ == 0 ? withIt : Home()))
            .Json("DELETE", "/profiles/{id}/watch-state/{id}/position", "", 204);
        var home = new HomeViewModel(B.SignIn(server), new HomeRoute());
        await home.AppearAsync();
        await home.DismissCommand.ExecuteAsync(new Card(B.Id(10).ToString(), "Lantern", null, null, CardShape.Landscape, 0, new ItemRoute(B.Id(10))));

        Assert.Single(server.Sent("DELETE", $"/profiles/{B.Profile}/watch-state/{B.Id(10)}/position"));
        Assert.Null(home.Hero);
        Assert.Null(home.Notice);
    }

    [Fact]
    public async Task ADismissThatFailsSaysWhyAndKeepsWhatShows()
    {
        var (server, home) = Screen(Home(Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000)))));
        server.On("DELETE", "/profiles/{id}/watch-state/{id}/position", _ => FakeServer.Refusal(500, "internal", "Broken."));
        await home.AppearAsync();
        await home.DismissCommand.ExecuteAsync(new Card(B.Id(10).ToString(), "Lantern", null, null, CardShape.Landscape, 0, new ItemRoute(B.Id(10))));
        Assert.Equal("Broken.", home.Notice);
        Assert.NotNull(home.Hero);
    }

    [Fact]
    public async Task AWatchChangeToAShownTitleRereadsOnlyTheWatchingRows()
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Home(
            Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000))),
            Row("recently_added", Entry(B.Movie(40, "Fresh")))));
        var signedIn = B.SignIn(server);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();
        server.Json("GET", "/profiles/{id}/home", Home(Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 1_200_000)))));

        signedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = B.Id(10) });

        await B.Until(() => home.Hero?.Progress > 0.15);
        Assert.Contains("rows=continue_watching", server.Requests.Last().Query);
        Assert.Equal(["Recently added"], home.Shelves.Select(s => s.Title));
    }

    [Fact]
    public async Task AWatchChangeToATitleNotShownWaitsForHomeToBeShownAgain()
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Home(Row("recently_added", Entry(B.Movie(40, "Fresh")))));
        var signedIn = B.SignIn(server);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();
        home.Disappear();
        var reads = server.Requests.Count;
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Library });
        Assert.Equal(reads, server.Requests.Count);
        await home.AppearAsync();
        Assert.Equal(reads + 1, server.Requests.Count);
    }

    [Theory]
    [MemberData(nameof(ContractReadTests.Sets), MemberType = typeof(ContractReadTests))]
    public async Task RecordedHomeReads(string set)
    {
        var home = new HomeViewModel(B.SignIn(Contract.Server(set)), new HomeRoute());
        await home.AppearAsync();
        Assert.Null(home.Error);
        Assert.False(home.IsEmpty);
    }

    private static (FakeServer, HomeViewModel, ManualTime) AtEleven()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 31, 23, 0, 0, TimeSpan.Zero));
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Home());
        return (server, new HomeViewModel(server.SignIn(B.Me(), time: time), new HomeRoute()), time);
    }

    [Fact]
    public async Task AShownHomeReadsAgainOnceWhenTheLocalDayTurnsOver()
    {
        var (server, home, time) = AtEleven();
        await home.AppearAsync();
        time.Advance(TimeSpan.FromMinutes(59));
        Assert.Single(server.Sent("GET", "/profiles/{id}/home"));

        time.Advance(TimeSpan.FromMinutes(2));
        await B.Until(() => server.Sent("GET", "/profiles/{id}/home").Count == 2);
        Assert.Equal("2026-12-31", B.Query(server.Sent("GET", "/profiles/{id}/home")[0], "date"));
        Assert.Equal("2027-01-01", B.Query(server.Sent("GET", "/profiles/{id}/home")[1], "date"));

        time.Advance(TimeSpan.FromHours(24));
        await B.Until(() => server.Sent("GET", "/profiles/{id}/home").Count == 3);
        home.Dispose();
    }

    [Fact]
    public async Task AHiddenHomeWaitsForNothingAndReadsWhenShownOnANewDay()
    {
        var (server, home, time) = AtEleven();
        await home.AppearAsync();
        home.Disappear();
        time.Advance(TimeSpan.FromHours(3));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Single(server.Sent("GET", "/profiles/{id}/home"));

        await home.AppearAsync();
        Assert.Equal(2, server.Sent("GET", "/profiles/{id}/home").Count);
        Assert.Equal("2027-01-01", B.Query(server.Sent("GET", "/profiles/{id}/home")[1], "date"));
        home.Dispose();
    }

    [Fact]
    public async Task AHomeShownAgainOnTheSameDayReadsNothing()
    {
        var (server, home, time) = AtEleven();
        await home.AppearAsync();
        home.Disappear();
        time.Advance(TimeSpan.FromMinutes(30));
        await home.AppearAsync();
        Assert.Single(server.Sent("GET", "/profiles/{id}/home"));
        home.Dispose();
    }
}
