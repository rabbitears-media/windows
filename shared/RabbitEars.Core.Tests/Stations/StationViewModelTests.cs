using RabbitEars.Api.Models;
using RabbitEars.Core.Stations;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Stations;

public class StationViewModelTests
{
    private static readonly StillClock Clock = new(DateTimeOffset.Parse("2026-12-31T15:20:00Z"));

    private static readonly string OnAir =
        $$"""{"status":"on_air","positionMs":1200000,"now":{{Program(1, "Iron Man", "2026-12-31T15:00:00Z", "2026-12-31T16:00:00Z")}},"next":{{Program(2, "Alien", "2026-12-31T16:00:00Z", "2026-12-31T17:30:00Z", 5_400_000)}},"upNext":[]}""";

    private static FakeServer Server(string station)
    {
        var server = new FakeServer().Json("GET", "/stations/{id}", station);
        server.Json("GET", "/stations/{id}/schedule", Page(
            Program(0, "Earlier", "2026-12-31T14:00:00Z", "2026-12-31T15:00:00Z"),
            Program(1, "Iron Man", "2026-12-31T15:00:00Z", "2026-12-31T16:00:00Z"),
            Program(2, "Alien", "2026-12-31T16:00:00Z", "2026-12-31T17:30:00Z", 5_400_000)));
        return server;
    }

    private static StationViewModel Open(FakeServer server, Me? me = null, StillClock? clock = null) =>
        new(server.SignIn(me ?? Adult(), time: clock ?? Clock), new StationRoute(Guid.Parse(Id(7))));

    [Fact]
    public async Task ItShowsWhatIsOnTodaysProgramsAndTheStationsFacts()
    {
        var vm = Open(Server(Station(7, "Marvel", onAir: OnAir, extra: ",\"rating\":\"PG-13\"")));
        await vm.AppearAsync();
        Assert.Equal("Marvel", vm.Name);
        Assert.Equal("Movies station", vm.KindLabel);
        Assert.Equal("PG-13", vm.RatingLabel);
        Assert.Equal("Private", vm.VisibilityLabel);
        Assert.Equal("On now: Iron Man, 40m left.\nNext: Alien at 4:00 PM.", vm.Summary);
        Assert.Equal(
            [("2:00 PM", "Earlier", "1h", false, true), ("3:00 PM", "Iron Man", "1h", true, false), ("4:00 PM", "Alien", "1h 30m", false, false)],
            vm.Programs.Select(p => (p.Time, p.Title, p.Length, p.IsOnNow, p.IsPast)));
        Assert.Equal("", vm.ScheduleNote);
    }

    [Fact]
    public async Task TickMovesTheOnNowMarkWithoutAskingTheServer()
    {
        var clock = new StillClock(DateTimeOffset.Parse("2026-12-31T15:20:00Z"));
        var server = Server(Station(7, "Marvel", onAir: OnAir));
        var vm = Open(server, clock: clock);
        await vm.AppearAsync();
        var requests = server.Requests.Count;
        clock.Now = DateTimeOffset.Parse("2026-12-31T16:10:00Z");
        vm.Tick();
        Assert.Equal([true, true, false], vm.Programs.Select(p => p.IsPast));
        Assert.Equal([false, false, true], vm.Programs.Select(p => p.IsOnNow));
        Assert.Equal(requests, server.Requests.Count);
    }

    [Fact]
    public async Task OnlyTheOwnerAdultEditsAndAnEmptyDayIsSaid()
    {
        var mine = Open(new FakeServer().Json("GET", "/stations/{id}", Station(7, "Marvel")).Json("GET", "/stations/{id}/schedule", Page()));
        await mine.AppearAsync();
        Assert.True(mine.CanEdit);
        Assert.Equal("Nothing scheduled today.", mine.ScheduleNote);
        Assert.NotNull(mine.CreateRulesEditor());

        var shared = Open(new FakeServer().Json("GET", "/stations/{id}", Station(7, "Marvel", mine: false)).Json("GET", "/stations/{id}/schedule", Page()));
        await shared.AppearAsync();
        Assert.False(shared.CanEdit);
        Assert.False(shared.EditCommand.CanExecute(null));
        Assert.Null(shared.CreateRulesEditor());

        var kid = Open(new FakeServer().Json("GET", "/stations/{id}", Station(7, "Marvel")).Json("GET", "/stations/{id}/schedule", Page()), Kid());
        await kid.AppearAsync();
        Assert.False(kid.CanEdit);
    }

    [Fact]
    public async Task TuningInAndEditingGoToTheirRoutes()
    {
        var signedIn = Server(Station(7, "Marvel", onAir: OnAir)).SignIn(Adult(), time: Clock);
        var trail = new Trail(signedIn);
        var vm = new StationViewModel(signedIn, new StationRoute(Guid.Parse(Id(7))));
        await vm.AppearAsync();
        vm.TuneInCommand.Execute(null);
        vm.EditCommand.Execute(null);
        Route[] expected = [new StationPlayerRoute(Guid.Parse(Id(7))), new StationEditRoute(Guid.Parse(Id(7)))];
        Assert.Equal(expected, trail.Routes);
    }

    [Fact]
    public async Task ARefusedStationShowsTheServersWords()
    {
        var vm = Open(new FakeServer().On("GET", "/stations/{id}", _ => FakeServer.Refusal(404, "not_found", "No such station.")));
        await vm.AppearAsync();
        Assert.Equal("No such station.", vm.Error);
    }

    [Fact]
    public async Task OnlyThisStationsEventsReloadIt()
    {
        var server = Server(Station(7, "Marvel"));
        var signedIn = server.SignIn(Adult(), time: Clock);
        var vm = new StationViewModel(signedIn, new StationRoute(Guid.Parse(Id(7))));
        await vm.AppearAsync();
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Station, StationId = Guid.Parse(Id(8)) });
        Assert.Single(server.Sent("GET", "/stations/{id}"));
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Station, StationId = Guid.Parse(Id(7)) });
        await Until(() => server.Sent("GET", "/stations/{id}").Count == 2);
    }

    [Fact]
    public async Task AnImageFromALinkATitleOrAFileIsSentAsTheServerTakesItAndShownAfterAReload()
    {
        var server = Server(Station(7, "Marvel"));
        server.Json("PUT", "/stations/{id}/image", Station(7, "Marvel"));
        var vm = Open(server);
        await vm.AppearAsync();

        await vm.SetImageFromLinkAsync(" https://example.com/a.png ");
        Assert.Equal("""{"url":"https://example.com/a.png"}""", Assert.Single(server.Sent("PUT", "/stations/{id}/image")).Body);

        await vm.SetImageFromChoiceAsync(new ArtChoice(Guid.Parse(Id(3)), ArtworkKind.Backdrop, "Dune, backdrop", null));
        Assert.Equal($$"""{"itemId":"{{Id(3)}}","kind":"backdrop"}""", server.Sent("PUT", "/stations/{id}/image")[1].Body);

        await vm.SetImageFromFileAsync("JPEGDATA"u8.ToArray(), "image/jpeg");
        var upload = server.Sent("PUT", "/stations/{id}/image")[2];
        Assert.Equal("JPEGDATA", upload.Body);
        Assert.Equal("image/jpeg", upload.Request.Content!.Headers.ContentType!.MediaType);
        Assert.Null(vm.ImageError);
        Assert.Equal(4, server.Sent("GET", "/stations/{id}").Count);

        await vm.SetImageFromFileAsync(null, "image/jpeg");
        Assert.Equal(("That file is not an image.", 3), (vm.ImageError, server.Sent("PUT", "/stations/{id}/image").Count));
    }

    [Fact]
    public async Task RemovingTheImageDeletesItAndARefusalIsSaid()
    {
        var server = Server(Station(7, "Marvel", extra: ",\"imageUrl\":\"/api/v2/stations/a/image?v=1\""));
        server.Json("DELETE", "/stations/{id}/image", "", 204);
        var vm = Open(server);
        await vm.AppearAsync();
        Assert.Equal("/api/v2/stations/a/image?v=1", vm.ImageUrl);
        await vm.RemoveImageCommand.ExecuteAsync(null);
        Assert.Single(server.Sent("DELETE", "/stations/{id}/image"));

        server.On("DELETE", "/stations/{id}/image", _ => FakeServer.Refusal(403, "forbidden", "Only the owner."));
        await vm.RemoveImageCommand.ExecuteAsync(null);
        Assert.Equal("Only the owner.", vm.ImageError);
    }

    [Fact]
    public async Task ItsOwnImageEchoIsHeldButAnotherDevicesChangeIsNot()
    {
        var server = Server(Station(7, "Marvel"));
        server.Json("PUT", "/stations/{id}/image", Station(7, "Marvel"));
        var signedIn = server.SignIn(Adult(), time: Clock);
        var vm = new StationViewModel(signedIn, new StationRoute(Guid.Parse(Id(7))));
        await vm.AppearAsync();
        await vm.SetImageFromLinkAsync("https://example.com/a.png");
        var reads = server.Sent("GET", "/stations/{id}").Count;
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Station, StationId = Guid.Parse(Id(7)) });
        Assert.Equal(reads, server.Sent("GET", "/stations/{id}").Count);
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Station });
        await Until(() => server.Sent("GET", "/stations/{id}").Count == reads + 1);
    }

    [Fact]
    public async Task ArtChoicesAreAPosterPerTitleAndABackdropForMoviesAndTv()
    {
        var server = Server(Station(7, "Marvel"));
        server.Json("GET", $"/profiles/{Profile}/playlists/{Id(507)}/entries", Page(
            $$"""{"id":"{{Id(60)}}","playlistId":"{{Id(507)}}","position":0,"kind":"movie","itemId":"{{Id(1)}}","item":{{Item(1, "Iron Man")}}}""",
            $$"""{"id":"{{Id(61)}}","playlistId":"{{Id(507)}}","position":1,"kind":"movie","itemId":"{{Id(1)}}","item":{{Item(1, "Iron Man")}}}""",
            "{\"id\":\"" + Id(62) + "\",\"playlistId\":\"" + Id(507) + "\",\"position\":2,\"kind\":\"album\",\"itemId\":\"" + Id(2) + "\",\"album\":{\"id\":\"" + Id(2) + "\",\"title\":\"Salt\",\"posterUrl\":\"/p\"}}",
            $$"""{"id":"{{Id(63)}}","playlistId":"{{Id(507)}}","position":3,"kind":"collection","collectionId":"{{Id(3)}}"}"""));
        var vm = Open(server);
        await vm.AppearAsync();
        await vm.LoadArtChoicesAsync();
        Assert.Equal(
            [("Iron Man, poster", ArtworkKind.Poster, "/api/v2/artwork/poster/1"), ("Iron Man, backdrop", ArtworkKind.Backdrop, "/api/v2/artwork/backdrop/1"), ("Salt, poster", ArtworkKind.Poster, "/p")],
            vm.ArtChoices.Select(c => (c.Label, c.Kind, c.Artwork!)));
    }

    [Fact]
    public async Task AYouTubeStationsArtChoicesAreItsVideosAndChannelsArt()
    {
        var server = Server(Station(7, "Clips", "youtube"));
        server.Json("GET", $"/profiles/{Profile}/playlists/{Id(507)}/entries", Page(
            $$"""{"id":"{{Id(60)}}","playlistId":"{{Id(507)}}","position":0,"kind":"video","itemId":"{{Id(1)}}","video":{"id":"{{Id(1)}}","title":"Launch","posterUrl":"/v"} }""",
            $$"""{"id":"{{Id(61)}}","playlistId":"{{Id(507)}}","position":1,"kind":"channel","itemId":"{{Id(2)}}","channel":{"id":"{{Id(2)}}","title":"Space","posterUrl":"/c"} }"""));
        var vm = Open(server);
        await vm.AppearAsync();
        await vm.LoadArtChoicesAsync();
        Assert.Equal([("Launch, poster", "/v"), ("Space, poster", "/c")], vm.ArtChoices.Select(c => (c.Label, c.Artwork)));
    }
}
