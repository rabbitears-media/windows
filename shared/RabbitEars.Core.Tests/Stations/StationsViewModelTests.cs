using RabbitEars.Api.Models;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using RabbitEars.Core.Tests.Sync;
using static RabbitEars.Core.Tests.Stations.Fixtures;
using static RabbitEars.Core.Tests.Stations.StationKit;

namespace RabbitEars.Core.Tests.Stations;

public class StationsViewModelTests
{
    private const string Noon = "2026-12-31T15:20:00Z";

    private static string H(int hour) => $"2026-12-31T{hour:00}:00:00Z";

    [Fact]
    public async Task StationsAreListedByKindWithWhatIsOnAndAKindWeDoNotKnowIsLeftOut()
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(AdultMe(), time: At(Noon));
        await WriteAsync(signedIn, (db, changes) =>
        {
            db.Execute("UPDATE shown_metadata SET backdrop_path = '/b.jpg', backdrop_from = 'tmdb' WHERE item_id = ?1", Lantern);
            var marvel = Station(db, changes, "Marvel");
            Program(db, changes, marvel, Lantern, H(15), H(16));
            Program(db, changes, marvel, Movie(db, "Alien"), H(16), H(17));
            Station(db, changes, "Cozy", "tv");
            Station(db, changes, "Lofi", "music");
            Station(db, changes, "Holo", "holograms");
        });
        var vm = new StationsViewModel(signedIn, new StationsRoute());

        await vm.AppearAsync();

        var tile = Assert.Single(vm.Movies);
        Assert.Equal("On now: Lantern\nNext: Alien at 4:00 PM", tile.Card.Subtitle);
        Assert.Equal("/api/v2/artwork/w1280/b.jpg", tile.Card.Artwork);
        Assert.Equal(CardShape.Landscape, tile.Card.Shape);
        Assert.Equal("Cozy", Assert.Single(vm.Tv).Card.Title);
        Assert.Equal((CardShape.Square, "Off the air"), (Assert.Single(vm.Music).Card.Shape, Assert.Single(vm.Music).Card.Subtitle));
        Assert.Empty(vm.YouTube);
        Assert.Empty(server.Sent("GET", "/stations"));
    }

    [Fact]
    public async Task ARouteWithAKindListsOnlyThatKindsStationsInTilesAndNewStationsStartAsIt()
    {
        var signedIn = new FakeServer().SignIn(AdultMe(), time: At(Noon));
        await WriteAsync(signedIn, (db, changes) =>
        {
            Station(db, changes, "Marvel");
            Station(db, changes, "Radio", "music");
            Station(db, changes, "Lofi", "music");
        });
        var trail = new Trail(signedIn);
        var vm = new StationsViewModel(signedIn, new StationsRoute(PlaylistKind.Music));

        await vm.AppearAsync();
        vm.CreateCommand.Execute(null);

        Assert.Equal(["Lofi", "Radio"], vm.Tiles.Select(t => t.Card.Title));
        Assert.Empty(vm.Movies.Concat(vm.Tv).Concat(vm.Music).Concat(vm.YouTube));
        Assert.Equal<Route>([new StationEditRoute(null, Kind: PlaylistKind.Music)], trail.Routes);
    }

    [Fact]
    public async Task EveryKindHasASectionInPageOrderAndItsNewStationStartsAsThatKind()
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(AdultMe(), time: At(Noon));
        await WriteAsync(signedIn, (db, changes) => Station(db, changes, "Lofi", "music"));
        var trail = new Trail(signedIn);
        var vm = new StationsViewModel(signedIn, new StationsRoute());

        await vm.AppearAsync();
        vm.CreateOfCommand.Execute(PlaylistKind.Tv);

        Assert.Equal([("Movies", 0), ("TV", 0), ("Music", 1), ("YouTube", 0)], vm.Sections.Select(s => (s.Title, s.Tiles.Count)));
        Assert.All(vm.Sections, s => Assert.True(s.CanCreate));
        Assert.Equal<Route>([new StationEditRoute(null, Kind: PlaylistKind.Tv)], trail.Routes);
        Assert.All(new StationsViewModel(server.SignIn(KidMe()), new StationsRoute()).Sections, s => Assert.False(s.CanCreate));
    }

    [Fact]
    public async Task AStationsOwnImageIsItsArt()
    {
        var signedIn = new FakeServer().SignIn(AdultMe(), time: At(Noon));
        Guid station = default;
        await WriteAsync(signedIn, (db, changes) =>
        {
            station = Station(db, changes, "Marvel");
            db.Execute("INSERT INTO cover (id, station_id, playlist_id, item_id, backdrop, created_at) VALUES (?1, ?2, ?3, NULL, 0, 1)", Guid.CreateVersion7(), station, PlaylistOf(db, station));
        });
        var vm = new StationsViewModel(signedIn, new StationsRoute());

        await vm.AppearAsync();

        Assert.StartsWith($"/api/v2/stations/{station}/image?v=", vm.Movies[0].Card.Artwork);
    }

    [Fact]
    public async Task AStationRowChangeReadsAgainAndAnotherTableOrGroupDoesNot()
    {
        var signedIn = new FakeServer().SignIn(AdultMe(), time: At(Noon));
        await WriteAsync(signedIn, (db, changes) => Station(db, changes, "First"));
        var vm = new StationsViewModel(signedIn, new StationsRoute());
        await vm.AppearAsync();

        // A new station the change does not name (another group's) stays unread.
        await signedIn.Sync.Replica.WriteAsync(db =>
        {
            Station(db, new ReplicaChanges(), "Second");
            var changes = new ReplicaChanges();
            changes.Add("watch_state", new RowKey(SyncKit.Admin, Lantern));
            return (0, changes);
        });
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(["First"], vm.Movies.Select(t => t.Card.Title));

        await WriteAsync(signedIn, (db, changes) => changes.Add("station", new RowKey(Guid.CreateVersion7())));
        await Until(() => vm.Movies.Count == 2);
        Assert.Equal(["First", "Second"], vm.Movies.Select(t => t.Card.Title));
    }

    [Fact]
    public async Task AHiddenScreenReadsNothingUntilItIsShownAgain()
    {
        var signedIn = new FakeServer().SignIn(AdultMe(), time: At(Noon));
        await WriteAsync(signedIn, (db, changes) => Station(db, changes, "First"));
        var vm = new StationsViewModel(signedIn, new StationsRoute());
        await vm.AppearAsync();
        vm.Disappear();

        await WriteAsync(signedIn, (db, changes) => Station(db, changes, "Second"));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Single(vm.Movies);

        await vm.AppearAsync();
        Assert.Equal(["First", "Second"], vm.Movies.Select(t => t.Card.Title));
    }

    [Fact]
    public async Task WhenAProgramEndsWhatIsOnMovesWithNoCommit()
    {
        var time = new ManualTime(DateTimeOffset.Parse(Noon));
        var signedIn = new FakeServer().SignIn(AdultMe(), time: time);
        await WriteAsync(signedIn, (db, changes) =>
        {
            var station = Station(db, changes, "Marvel");
            Program(db, changes, station, Movie(db, "First"), H(15), H(16));
            Program(db, changes, station, Movie(db, "Second"), H(16), H(17));
        });
        var vm = new StationsViewModel(signedIn, new StationsRoute());
        await vm.AppearAsync();
        Assert.StartsWith("On now: First", vm.Movies[0].Card.Subtitle);

        time.Advance(TimeSpan.FromMinutes(41));

        await Until(() => vm.Movies[0].Card.Subtitle!.StartsWith("On now: Second", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ATileOpensItsPageOrTunesIn()
    {
        var signedIn = new FakeServer().SignIn(AdultMe(), time: At(Noon));
        Guid id = default;
        await WriteAsync(signedIn, (db, changes) => id = Station(db, changes, "Marvel"));
        var trail = new Trail(signedIn);
        var vm = new StationsViewModel(signedIn, new StationsRoute());
        await vm.AppearAsync();

        vm.OpenCommand.Execute(vm.Movies[0]);
        vm.TuneInCommand.Execute(vm.Movies[0]);
        vm.CreateCommand.Execute(null);

        Route[] expected = [new StationRoute(id), new StationPlayerRoute(id), new StationEditRoute(null)];
        Assert.Equal(expected, trail.Routes);
    }

    [Fact]
    public async Task AMusicTileTunesInToNowPlaying()
    {
        var signedIn = new FakeServer().SignIn(AdultMe(), time: At(Noon));
        Guid id = default;
        await WriteAsync(signedIn, (db, changes) => id = Station(db, changes, "Radio", "music"));
        var trail = new Trail(signedIn);
        var vm = new StationsViewModel(signedIn, new StationsRoute());
        await vm.AppearAsync();

        vm.TuneInCommand.Execute(vm.Music[0]);

        Assert.Equal<Route>([new NowPlayingRoute(id)], trail.Routes);
    }

    [Fact]
    public void OnlyAnAdultMakesStations()
    {
        var server = new FakeServer();
        Assert.True(new StationsViewModel(server.SignIn(AdultMe()), new StationsRoute()).CanCreate);
        Assert.False(new StationsViewModel(server.SignIn(KidMe()), new StationsRoute()).CanCreate);
    }
}
