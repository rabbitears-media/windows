using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Sync;
using static RabbitEars.Core.Tests.Stations.Fixtures;
using static RabbitEars.Core.Tests.Stations.StationKit;

namespace RabbitEars.Core.Tests.Stations;

public class StationViewModelTests
{
    private const string Noon = "2026-12-31T15:20:00Z";

    private static string H(int hour, int minute = 0) => $"2026-12-31T{hour:00}:{minute:00}:00Z";

    /// <summary>Marvel: Earlier 14:00 to 15:00, Iron Man 15:00 to 16:00, Alien 16:00 to 17:30.</summary>
    private static async Task<(SignedIn SignedIn, Guid Station, FakeServer Server)> Marvel(Me? me = null, StillClock? clock = null, Guid? owner = null, string visibility = "private", string? rating = null)
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(me ?? AdultMe(), time: clock ?? At(Noon));
        Guid station = default;
        await WriteAsync(signedIn, (db, changes) =>
        {
            station = Station(db, changes, "Marvel", owner: owner, visibility: visibility, rating: rating);
            Program(db, changes, station, Movie(db, "Earlier"), H(14), H(15));
            Program(db, changes, station, Movie(db, "Iron Man"), H(15), H(16));
            Program(db, changes, station, Movie(db, "Alien"), H(16), H(17, 30));
        });
        return (signedIn, station, server);
    }

    [Fact]
    public async Task ItShowsWhatIsOnTodaysProgramsAndTheStationsFacts()
    {
        var (signedIn, station, _) = await Marvel(rating: "PG-13");
        var vm = new StationViewModel(signedIn, new StationRoute(station));

        await vm.AppearAsync();

        Assert.Equal(("Marvel", "Movies station", "PG-13", "Private"), (vm.Name, vm.KindLabel, vm.RatingLabel, vm.VisibilityLabel));
        Assert.Equal("On now: Iron Man, 40m left.\nNext: Alien at 4:00 PM.", vm.Summary);
        Assert.Equal(
            [("2:00 PM", "Earlier", "1h", false, true), ("3:00 PM", "Iron Man", "1h", true, false), ("4:00 PM", "Alien", "1h 30m", false, false)],
            vm.Programs.Select(p => (p.Time, p.Title, p.Length, p.IsOnNow, p.IsPast)));
        Assert.Equal("", vm.ScheduleNote);
    }

    [Fact]
    public async Task TickMovesTheOnNowMarkWithoutAskingAnyone()
    {
        var clock = At(Noon);
        var (signedIn, station, server) = await Marvel(clock: clock);
        var vm = new StationViewModel(signedIn, new StationRoute(station));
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
        var server = new FakeServer();
        var signedIn = server.SignIn(AdultMe(), time: At(Noon));
        Guid mine = default, theirs = default;
        await WriteAsync(signedIn, (db, changes) =>
        {
            mine = Station(db, changes, "Mine");
            theirs = Station(db, changes, "Theirs", owner: SyncKit.Kid, visibility: "server");
        });

        var owner = new StationViewModel(signedIn, new StationRoute(mine));
        await owner.AppearAsync();
        Assert.True(owner.CanEdit);
        Assert.Equal("Nothing scheduled today.", owner.ScheduleNote);
        Assert.NotNull(owner.CreateRulesEditor());

        var shared = new StationViewModel(signedIn, new StationRoute(theirs));
        await shared.AppearAsync();
        Assert.False(shared.CanEdit);
        Assert.False(shared.EditCommand.CanExecute(null));
        Assert.Null(shared.CreateRulesEditor());
    }

    [Fact]
    public async Task AKidSeesAStationItMayButNeverEditsIt()
    {
        var (signedIn, station, _) = await Marvel(KidMe(), owner: SyncKit.Kid, visibility: "server");
        var vm = new StationViewModel(signedIn, new StationRoute(station));

        await vm.AppearAsync();

        Assert.Equal(("Marvel", false), (vm.Name, vm.CanEdit));
    }

    [Fact]
    public async Task AStationTheProfileMayNotSeeIsNotAvailable()
    {
        var (signedIn, station, _) = await Marvel(KidMe());
        var vm = new StationViewModel(signedIn, new StationRoute(station));

        await vm.AppearAsync();

        Assert.Equal(("Not available.", ""), (vm.Error, vm.Name));
    }

    [Fact]
    public async Task TuningInAndEditingGoToTheirRoutes()
    {
        var (signedIn, station, _) = await Marvel();
        var trail = new Trail(signedIn);
        var vm = new StationViewModel(signedIn, new StationRoute(station));
        await vm.AppearAsync();

        vm.TuneInCommand.Execute(null);
        vm.EditCommand.Execute(null);

        Route[] expected = [new StationPlayerRoute(station), new StationEditRoute(station)];
        Assert.Equal(expected, trail.Routes);
    }

    [Fact]
    public async Task TuningInAMusicStationGoesToNowPlaying()
    {
        var (signedIn, _, _) = await Marvel();
        Guid radio = default;
        await WriteAsync(signedIn, (db, changes) => radio = Station(db, changes, "Radio", "music"));
        var trail = new Trail(signedIn);
        var vm = new StationViewModel(signedIn, new StationRoute(radio));
        await vm.AppearAsync();

        vm.TuneInCommand.Execute(null);

        Assert.Equal<Route>([new NowPlayingRoute(radio)], trail.Routes);
    }

    [Fact]
    public async Task AChangeToAStationReadsItAgainAndAHiddenScreenWaitsUntilShown()
    {
        var (signedIn, station, _) = await Marvel();
        var vm = new StationViewModel(signedIn, new StationRoute(station));
        await vm.AppearAsync();

        await WriteAsync(signedIn, (db, changes) =>
        {
            db.Execute("UPDATE station SET name = 'Renamed' WHERE id = ?1", station);
            changes.Add("station", new RowKey(station));
        });
        await Until(() => vm.Name == "Renamed");

        vm.Disappear();
        await WriteAsync(signedIn, (db, changes) =>
        {
            db.Execute("UPDATE station SET name = 'Hidden change' WHERE id = ?1", station);
            changes.Add("station", new RowKey(station));
        });
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal("Renamed", vm.Name);
        await vm.AppearAsync();
        Assert.Equal("Hidden change", vm.Name);
    }

    [Fact]
    public async Task ACoverThatArrivesBySyncShowsAsTheImage()
    {
        var (signedIn, station, server) = await Marvel();
        server.Json("PUT", "/stations/{id}/image", Fixtures.Station(7, "Marvel"));
        var vm = new StationViewModel(signedIn, new StationRoute(station));
        await vm.AppearAsync();
        Assert.Null(vm.ImageUrl);

        await vm.SetImageFromLinkAsync(" https://example.com/a.png ");
        Assert.Equal("""{"url":"https://example.com/a.png"}""", Assert.Single(server.Sent("PUT", "/stations/{id}/image")).Body);
        await WriteAsync(signedIn, (db, changes) =>
        {
            db.Execute("INSERT INTO cover (id, station_id, playlist_id, item_id, backdrop, created_at) VALUES (?1, ?2, ?3, NULL, 0, 1)", Guid.CreateVersion7(), station, PlaylistOf(db, station));
            changes.Add("cover", new RowKey(station));
        });

        await Until(() => vm.ImageUrl is not null);
        Assert.StartsWith($"/api/v2/stations/{station}/image?v=", vm.ImageUrl);
    }

    [Fact]
    public async Task AnImageFromALinkATitleOrAFileIsSentAsTheServerTakesIt()
    {
        var (signedIn, station, server) = await Marvel();
        server.Json("PUT", "/stations/{id}/image", Fixtures.Station(7, "Marvel"));
        var vm = new StationViewModel(signedIn, new StationRoute(station));
        await vm.AppearAsync();

        await vm.SetImageFromChoiceAsync(new ArtChoice(Guid.Parse(Id(3)), ArtworkKind.Backdrop, "Dune, backdrop", null));
        Assert.Equal($$"""{"itemId":"{{Id(3)}}","kind":"backdrop"}""", Assert.Single(server.Sent("PUT", "/stations/{id}/image")).Body);

        await vm.SetImageFromFileAsync("JPEGDATA"u8.ToArray(), "image/jpeg");
        var upload = server.Sent("PUT", "/stations/{id}/image")[1];
        Assert.Equal("JPEGDATA", upload.Body);
        Assert.Equal("image/jpeg", upload.Request.Content!.Headers.ContentType!.MediaType);
        Assert.Null(vm.ImageError);

        Assert.False(await vm.SetImageFromFileAsync(null, "image/jpeg"));
        Assert.Equal(("That file is not an image.", 2), (vm.ImageError, server.Sent("PUT", "/stations/{id}/image").Count));

        Assert.False(await vm.SetImageFromLinkAsync("  "));
        Assert.Equal(2, server.Sent("PUT", "/stations/{id}/image").Count);
        Assert.True(await vm.SetImageFromLinkAsync("https://example.com/a.png"));
        Assert.Equal((null, true), (vm.ImageError, vm.ImageIdle));
    }

    [Fact]
    public async Task RemovingTheImageDeletesItAndARefusalIsSaid()
    {
        var (signedIn, station, server) = await Marvel();
        server.Json("DELETE", "/stations/{id}/image", "", 204);
        var vm = new StationViewModel(signedIn, new StationRoute(station));
        await vm.AppearAsync();

        await vm.RemoveImageCommand.ExecuteAsync(null);
        Assert.Single(server.Sent("DELETE", "/stations/{id}/image"));

        server.On("DELETE", "/stations/{id}/image", _ => FakeServer.Refusal(403, "forbidden", "Only the owner."));
        await vm.RemoveImageCommand.ExecuteAsync(null);
        Assert.Equal("Only the owner.", vm.ImageError);

        server.Unreachable = true;
        await vm.RemoveImageCommand.ExecuteAsync(null);
        Assert.Equal("Can’t reach that server.", vm.ImageError);
        await vm.SetImageFromLinkAsync("https://example.com/a.png");
        Assert.Equal("Can’t reach that server.", vm.ImageError);
    }

    [Fact]
    public async Task ArtChoicesAreTheReplicaEntriesOfAPlaylistTheProfileReaches()
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(AdultMe(), time: At(Noon));
        Guid mine = default, theirs = default;
        await WriteAsync(signedIn, (db, changes) =>
        {
            mine = Station(db, changes, "Mine");
            theirs = Station(db, changes, "Theirs", owner: SyncKit.Kid, visibility: "server");
            var (iron, alien) = (Movie(db, "Iron Man"), Movie(db, "Alien"));
            foreach (var (station, items) in new[] { (mine, new[] { iron, iron, alien }), (theirs, [iron]) })
                for (var i = 0; i < items.Length; i++)
                    db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, ?4, 1)",
                        Guid.CreateVersion7(), PlaylistOf(db, station), items[i], $"a{i}");
        });
        var owner = new StationViewModel(signedIn, new StationRoute(mine));
        var shared = new StationViewModel(signedIn, new StationRoute(theirs));
        await owner.AppearAsync();
        await shared.AppearAsync();

        await owner.LoadArtChoicesAsync();
        await shared.LoadArtChoicesAsync();

        Assert.Equal(
            [("Iron Man, poster", ArtworkKind.Poster), ("Iron Man, backdrop", ArtworkKind.Backdrop), ("Alien, poster", ArtworkKind.Poster), ("Alien, backdrop", ArtworkKind.Backdrop)],
            owner.ArtChoices.Select(c => (c.Label, c.Kind)));
        Assert.Empty(shared.ArtChoices);
        Assert.Equal(("", "Nothing in it has artwork to pick."), (owner.ArtNote, shared.ArtNote));
        Assert.DoesNotContain(server.Requests, r => r.Path.Contains("/entries"));
    }
}
