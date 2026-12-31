using RabbitEars.Api.Models;
using RabbitEars.Core.Stations;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Stations;

public class StationsViewModelTests
{
    private static readonly StillClock Clock = new(DateTimeOffset.Parse("2026-12-31T15:20:00Z"));

    private static string OnAir(string title) =>
        $$"""{"status":"on_air","positionMs":600000,"now":{{Program(1, title, "2026-12-31T15:00:00Z", "2026-12-31T16:00:00Z")}},"next":{{Program(2, "Alien", "2026-12-31T16:00:00Z", "2026-12-31T17:00:00Z")}},"upNext":[]}""";

    [Fact]
    public async Task StationsAreListedByKindWithWhatIsOnAndAKindWeDoNotKnowIsLeftOut()
    {
        var server = new FakeServer().Json("GET", "/stations", Page(
            Station(1, "Marvel", onAir: OnAir("Iron Man")),
            Station(2, "Cozy", "tv"),
            Station(3, "Lofi", "music"),
            Station(4, "Holo", "holograms")));
        var vm = new StationsViewModel(server.SignIn(Adult(), time: Clock), new StationsRoute());
        await vm.AppearAsync();
        var marvel = Assert.Single(vm.Movies);
        Assert.Equal("On now: Iron Man\nNext: Alien at 4:00 PM", marvel.Card.Subtitle);
        Assert.Equal("/api/v2/artwork/backdrop/1", marvel.Card.Artwork);
        Assert.Equal(CardShape.Landscape, marvel.Card.Shape);
        Assert.Equal(new StationRoute(Guid.Parse(Id(1))), marvel.Card.Route);
        Assert.Equal("Cozy", Assert.Single(vm.Tv).Card.Title);
        Assert.Equal(CardShape.Square, Assert.Single(vm.Music).Card.Shape);
        Assert.Empty(vm.YouTube);
        Assert.Equal("Off the air", Assert.Single(vm.Music).Card.Subtitle);
    }

    [Fact]
    public async Task EveryPageIsRead()
    {
        var server = new FakeServer().On("GET", "/stations", sent => FakeServer.Answer(200, sent.Query.Contains("offset=200")
            ? Page(Station(2, "Second"))
            : """{"items":[""" + Station(1, "First") + """],"total":2,"nextOffset":200}"""));
        var vm = new StationsViewModel(server.SignIn(Adult(), time: Clock), new StationsRoute());
        await vm.AppearAsync();
        Assert.Equal(["First", "Second"], vm.Movies.Select(t => t.Card.Title));
    }

    [Fact]
    public async Task AStationsOwnImageIsItsArtAndAReloadKeepsTheTilesInPlace()
    {
        var calls = 0;
        var server = new FakeServer().On("GET", "/stations", _ =>
            FakeServer.Answer(200, Page(Station(1, "Marvel", extra: $",\"imageUrl\":\"/api/v2/stations/a/image?v={++calls}\""))));
        var vm = new StationsViewModel(server.SignIn(Adult(), time: Clock), new StationsRoute());
        await vm.AppearAsync();
        var first = vm.Movies[0];
        Assert.Equal("/api/v2/stations/a/image?v=1", first.Card.Artwork);
        await vm.ReloadAsync();
        Assert.Equal("/api/v2/stations/a/image?v=2", vm.Movies[0].Card.Artwork);
    }

    [Fact]
    public async Task OnlyAStationEventReloadsItAndOnlyWhileShown()
    {
        var server = new FakeServer().Json("GET", "/stations", Page(Station(1, "Marvel")));
        var signedIn = server.SignIn(Adult(), time: Clock);
        var vm = new StationsViewModel(signedIn, new StationsRoute());
        await vm.AppearAsync();
        Assert.Single(server.Sent("GET", "/stations"));

        signedIn.Live.Dispatch(new Event { Kind = EventKind.Playlist });
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = Guid.NewGuid() });
        Assert.Single(server.Sent("GET", "/stations"));

        signedIn.Live.Dispatch(new Event { Kind = EventKind.Station, StationId = Guid.Parse(Id(1)) });
        await Until(() => server.Sent("GET", "/stations").Count == 2);

        vm.Disappear();
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Station, StationId = Guid.Parse(Id(1)) });
        Assert.Equal(2, server.Sent("GET", "/stations").Count);
        await vm.AppearAsync();
        Assert.Equal(3, server.Sent("GET", "/stations").Count);
    }

    [Fact]
    public async Task ATileOpensItsPageOrTunesIn()
    {
        var server = new FakeServer().Json("GET", "/stations", Page(Station(1, "Marvel")));
        var signedIn = server.SignIn(Adult(), time: Clock);
        var trail = new Trail(signedIn);
        var vm = new StationsViewModel(signedIn, new StationsRoute());
        await vm.AppearAsync();
        vm.OpenCommand.Execute(vm.Movies[0]);
        vm.TuneInCommand.Execute(vm.Movies[0]);
        vm.CreateCommand.Execute(null);
        Route[] expected = [new StationRoute(Guid.Parse(Id(1))), new StationPlayerRoute(Guid.Parse(Id(1))), new StationEditRoute(null)];
        Assert.Equal(expected, trail.Routes);
    }

    [Fact]
    public void OnlyAnAdultMakesStations()
    {
        var server = new FakeServer();
        Assert.True(new StationsViewModel(server.SignIn(Adult()), new StationsRoute()).CanCreate);
        Assert.False(new StationsViewModel(server.SignIn(Kid()), new StationsRoute()).CanCreate);
    }

    [Fact]
    public async Task AFailedFirstLoadShowsTheServersWordsAndARetryLoads()
    {
        var fail = true;
        var server = new FakeServer().On("GET", "/stations", _ => fail ? FakeServer.Refusal(500, "internal", "Down.") : FakeServer.Answer(200, Page(Station(1, "Marvel"))));
        var vm = new StationsViewModel(server.SignIn(Adult(), time: Clock), new StationsRoute());
        await vm.AppearAsync();
        Assert.Equal("Down.", vm.Error);
        fail = false;
        await vm.ReloadAsync();
        Assert.Null(vm.Error);
        Assert.Single(vm.Movies);
    }
}
