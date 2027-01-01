using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Sync;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.Fixtures;
using static RabbitEars.Core.Tests.Stations.StationKit;

namespace RabbitEars.Core.Tests.Stations;

public class StationEditViewModelTests
{
    private static readonly string Entries = $"/profiles/{SyncKit.Admin}/playlists/{{id}}/entries";

    private static (StationEditViewModel Vm, FakeServer Server, Trail Trail, SignedIn SignedIn) New(Guid? station = null, Me? me = null, AddTarget? adds = null)
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(me ?? AdultMe());
        return (new StationEditViewModel(signedIn, new StationEditRoute(station, adds)), server, new Trail(signedIn), signedIn);
    }

    /// <summary>What the queue sends for an operation, flushed to the fake server.</summary>
    private static async Task<List<JsonElement>> Sent(SignedIn signedIn, FakeServer server, string operation)
    {
        await signedIn.Sync.Queue.FlushAsync();
        return [.. server.Sent("POST", "/sync/actions").SelectMany(s => s.Json.GetProperty("actions").EnumerateArray()).Where(a => a.GetProperty("operationId").GetString() == operation)];
    }

    private static async Task<Guid> Existing(SignedIn signedIn, Action<Microsoft.Data.Sqlite.SqliteConnection, Guid>? more = null, string name = "Marvel", string kind = "movies", string visibility = "private")
    {
        Guid id = default;
        await WriteAsync(signedIn, (db, changes) =>
        {
            id = Station(db, changes, name, kind, visibility: visibility, timing: kind == "tv" ? "half_hour" : "hour");
            more?.Invoke(db, id);
        });
        return id;
    }

    [Fact]
    public async Task ANewStationIsMadeHereWithClientIdsQueuedAndOpenedOnceMade()
    {
        var (vm, server, trail, signedIn) = New();
        await vm.AppearAsync();
        Assert.False(vm.CanSave);
        vm.Name = "  Marvel  ";
        vm.Order = StationOrder.Random;
        vm.Visibility = StationInput_visibility.Household;
        Assert.True(vm.CanSave);

        await vm.SaveCommand.ExecuteAsync(null);

        var route = Assert.IsType<StationRoute>(Assert.Single(trail.Routes));
        Assert.Equal(1, trail.Backs);
        var station = await ReadAsync(signedIn, db => StationRows.Get(db, SyncKit.Admin, route.StationId, DateTimeOffset.UtcNow, TimeZoneInfo.Utc));
        Assert.Equal(("Marvel", StationOrder.Random, StationVisibility.Household, StationTiming.Hour), (station!.Name, station.Order, station.Visibility, station.Timing));
        var action = Assert.Single(await Sent(signedIn, server, "createStation"));
        var sent = action.GetProperty("body");
        Assert.Equal((route.StationId.ToString(), "/stations"), (sent.GetProperty("id").GetString(), action.GetProperty("path").GetString()));
        Assert.Equal(station.PlaylistId.ToString(), sent.GetProperty("ownPlaylistId").GetString());
        Assert.Equal(
            new[] { "movies", "Marvel", "random", "hour", "household" },
            new[] { "kind", "name", "order", "timing", "visibility" }.Select(k => sent.GetProperty(k).GetString()));
    }

    [Fact]
    public void TheKindDecidesTheTimingUntilTheStationExists()
    {
        var (vm, _, _, _) = New();
        Assert.Equal(StationTiming.Hour, vm.Timing);
        vm.Kind = PlaylistKind.Tv;
        Assert.Equal(StationTiming.Half_hour, vm.Timing);
        vm.Kind = PlaylistKind.Music;
        Assert.Equal(StationTiming.Continuous, vm.Timing);
        vm.Kind = PlaylistKind.Youtube;
        Assert.Equal(StationTiming.Continuous, vm.Timing);
    }

    [Fact]
    public async Task ContinuousKeepsNoDaysOrTimesAndChosenKeepsTheSelectedDaysInWeekOrderWithRangeIds()
    {
        var (vm, server, _, signedIn) = New();
        vm.Name = "Marvel";
        vm.Days[4].IsOn = true;
        vm.Days[0].IsOn = true;
        vm.AddTimeRangeCommand.Execute(null);
        await vm.SaveCommand.ExecuteAsync(null);
        var continuous = Assert.Single(await Sent(signedIn, server, "createStation")).GetProperty("body");
        Assert.Empty(continuous.GetProperty("days").EnumerateArray());
        Assert.Empty(continuous.GetProperty("times").EnumerateArray());

        // The first save made the station; a fresh editor chooses a schedule.
        var (chosenVm, chosenServer, _, chosenSignedIn) = New();
        chosenVm.Name = "Marvel";
        chosenVm.ScheduleChosen = true;
        chosenVm.Days[4].IsOn = true;
        chosenVm.Days[0].IsOn = true;
        chosenVm.AddTimeRangeCommand.Execute(null);
        await chosenVm.SaveCommand.ExecuteAsync(null);
        var chosen = Assert.Single(await Sent(chosenSignedIn, chosenServer, "createStation")).GetProperty("body");
        Assert.Equal(["monday", "friday"], chosen.GetProperty("days").EnumerateArray().Select(d => d.GetString()));
        var range = Assert.Single(chosen.GetProperty("times").EnumerateArray());
        Assert.Equal(("18:00", "22:00"), (range.GetProperty("from").GetString(), range.GetProperty("to").GetString()));
        Assert.True(Guid.TryParse(range.GetProperty("id").GetString(), out _));
    }

    [Fact]
    public async Task ARangeHoldingNoStartIsRefusedHereInTheServersWords()
    {
        var (vm, server, _, signedIn) = New();
        vm.Name = "Marvel";
        vm.ScheduleChosen = true;
        vm.Times.Add(new TimeRangeDraft("20:05", "20:25"));

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("20:05 to 20:25 holds no hour start, so nothing would air", vm.ScheduleError);
        Assert.Empty(await Sent(signedIn, server, "createStation"));
        vm.Timing = StationTiming.Continuous;
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Null(vm.ScheduleError);
        Assert.Single(await Sent(signedIn, server, "createStation"));
    }

    [Fact]
    public async Task AnEditLoadsTheStationKeepsItsKindAndAChangedRangeGetsANewId()
    {
        var (_, server, trail, signedIn) = New();
        var (kept, changed) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var id = await Existing(signedIn, (db, station) =>
        {
            db.Execute("INSERT INTO station_day VALUES (?1, 6), (?1, 1)", station);
            db.Execute("INSERT INTO station_time VALUES (?1, ?3, 1080, 1320), (?2, ?3, 540, 600)", kept, changed, station);
        }, kind: "tv");
        var vm = new StationEditViewModel(signedIn, new StationEditRoute(id));
        await vm.AppearAsync();
        Assert.Equal(("Marvel", PlaylistKind.Tv, "TV station", true), (vm.Name, vm.Kind, vm.KindLabel, vm.ScheduleChosen));
        Assert.Equal(StationTiming.Half_hour, vm.Timing);
        Assert.Equal(["Mon", "Sat"], vm.Days.Where(d => d.IsOn).Select(d => d.Label));
        vm.Kind = PlaylistKind.Movies;
        Assert.Equal(StationTiming.Half_hour, vm.Timing);
        vm.Kind = PlaylistKind.Tv;

        vm.Times.Single(t => t.Id == changed).ToTime = TimeSpan.FromHours(11);
        await vm.SaveCommand.ExecuteAsync(null);

        var action = Assert.Single(await Sent(signedIn, server, "replaceStation"));
        Assert.Equal(($"/stations/{id}", "PUT"), (action.GetProperty("path").GetString(), action.GetProperty("method").GetString()));
        var times = action.GetProperty("body").GetProperty("times").EnumerateArray().OrderBy(t => t.GetProperty("from").GetString()).ToList();
        Assert.Equal(("09:00", "11:00"), (times[0].GetProperty("from").GetString(), times[0].GetProperty("to").GetString()));
        Assert.NotEqual(changed.ToString(), times[0].GetProperty("id").GetString());
        Assert.Equal(kept.ToString(), times[1].GetProperty("id").GetString());
        Assert.True(vm.AsksReschedule);
        Assert.Empty(trail.Routes);
        Assert.Equal(0, trail.Backs);
    }

    [Fact]
    public async Task NowQueuesTheRescheduleLaterNothingAndAServerStationSendsNoVisibility()
    {
        var (_, server, trail, signedIn) = New();
        var id = await Existing(signedIn, visibility: "server");
        var vm = new StationEditViewModel(signedIn, new StationEditRoute(id));
        await vm.AppearAsync();
        Assert.True(vm.IsServerWide);

        await vm.SaveCommand.ExecuteAsync(null);
        Assert.False(Assert.Single(await Sent(signedIn, server, "replaceStation")).GetProperty("body").TryGetProperty("visibility", out _));
        await vm.RescheduleAsync(now: false);
        Assert.Empty(await Sent(signedIn, server, "rescheduleStation"));
        Assert.Equal(1, trail.Backs);

        await vm.RescheduleAsync(now: true);
        Assert.Equal($"/stations/{id}/reschedule", Assert.Single(await Sent(signedIn, server, "rescheduleStation")).GetProperty("path").GetString());
        Assert.Equal((2, false), (trail.Backs, vm.AsksReschedule));
    }

    [Fact]
    public async Task DeletingLeavesTheEditorAndTheStationsPageAndTheStationIsGoneAtOnce()
    {
        var (_, server, trail, signedIn) = New();
        var id = await Existing(signedIn);
        var vm = new StationEditViewModel(signedIn, new StationEditRoute(id));
        await vm.AppearAsync();
        Assert.Equal("Delete “Marvel”?", vm.DeleteQuestion);

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(2, trail.Backs);
        Assert.Null(await StationReads.StationAsync(signedIn, id));
        Assert.Equal(($"/stations/{id}", "DELETE"), ((await Sent(signedIn, server, "deleteStation"))[0].GetProperty("path").GetString(), "DELETE"));
    }

    [Fact]
    public async Task AStationTheProfileDoesNotOwnCannotBeDeleted()
    {
        var (_, _, _, signedIn) = New();
        Guid id = default;
        await WriteAsync(signedIn, (db, changes) => id = Station(db, changes, "Theirs", owner: SyncKit.Kid, visibility: "server"));
        var vm = new StationEditViewModel(signedIn, new StationEditRoute(id));

        await vm.AppearAsync();

        Assert.False(vm.CanDelete);
    }

    [Fact]
    public void ARangesTimePickerAndItsTextAgree()
    {
        var range = new TimeRangeDraft("18:30", "02:05");
        Assert.Equal((TimeSpan.FromMinutes(18 * 60 + 30), TimeSpan.FromMinutes(125)), (range.FromTime, range.ToTime));
        range.FromTime = TimeSpan.FromMinutes(9 * 60 + 5);
        Assert.Equal("09:05", range.From);
    }

    [Fact]
    public async Task ANewStationMadeForATitleTakesItsKindFlushesItFirstPutsTheTitleInAndCloses()
    {
        var (vm, server, trail, _) = New(adds: new AddTarget(PlaylistKind.Tv, P(50)));
        server.Json("POST", Entries, Entry(1, "Alien"), 201);
        Assert.Equal((PlaylistKind.Tv, StationTiming.Half_hour), (vm.Kind, vm.Timing));
        vm.Name = "Sitcoms";

        await vm.SaveCommand.ExecuteAsync(null);

        var added = Assert.Single(server.Sent("POST", Entries));
        var created = Assert.Single(server.Sent("POST", "/sync/actions"));
        Assert.True(server.Requests.IndexOf(created) < server.Requests.IndexOf(added));
        var playlist = created.Json.GetProperty("actions")[0].GetProperty("body").GetProperty("ownPlaylistId").GetString();
        Assert.Contains(playlist!, added.Path);
        Assert.Equal(Id(50), added.Json.GetProperty("itemId").GetString());
        Assert.Equal((1, 0, false), (trail.Backs, trail.Routes.Count, vm.CanSave));
    }

    [Fact]
    public async Task ANewStationForATitleOfSeveralEditionsAsksWhichThenPutsThatOneIn()
    {
        var (vm, server, trail, _) = New(adds: new AddTarget(PlaylistKind.Movies, P(50)));
        var calls = 0;
        server.On("POST", Entries, _ => ++calls == 1
                ? FakeServer.Answer(400, """{"code":"bad_request","message":"Choose an edition.","fields":[{"field":"editionId","message":"Choose an edition."}]}""")
                : FakeServer.Answer(201, Entry(1, "Alien")))
            .Json("GET", "/items/{id}", $$"""{"id":"{{Id(50)}}","kind":"movie","editions":[{"id":"{{Id(901)}}","name":"Theatrical"},{"id":"{{Id(902)}}","name":"Extended"}]}""");
        vm.Name = "Marvel";

        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal((true, 0, false), (vm.AsksEdition, trail.Backs, vm.CanSave));
        Assert.Equal(["Theatrical", "Extended"], vm.Editions.Select(e => e.Label));

        await vm.ChooseEditionCommand.ExecuteAsync(vm.Editions[1]);
        Assert.Equal(Id(902), server.Sent("POST", Entries)[^1].Json.GetProperty("editionId").GetString());
        Assert.Equal((false, 1), (vm.AsksEdition, trail.Backs));
        Assert.Single(server.Sent("POST", "/sync/actions").SelectMany(s => s.Json.GetProperty("actions").EnumerateArray()), a => a.GetProperty("operationId").GetString() == "createStation");
    }

    [Fact]
    public async Task ARefusedAddSaysWhyAndNeverMakesASecondStation()
    {
        var (vm, server, trail, signedIn) = New(adds: new AddTarget(PlaylistKind.Movies, CollectionId: P(60)));
        server.On("POST", Entries, _ => FakeServer.Refusal(400, "wrong_kind", "The item does not belong in this kind of playlist."));
        vm.Name = "Marvel";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(("The item does not belong in this kind of playlist.", false, 0), (vm.FormError, vm.CanSave, trail.Backs));
        Assert.Single(await Sent(signedIn, server, "createStation"));
    }

    [Fact]
    public void AnExistingStationIgnoresWhatTheRouteAdds()
    {
        var (vm, _, _, _) = New(Guid.CreateVersion7(), adds: new AddTarget(PlaylistKind.Music, P(50)));
        Assert.Equal(PlaylistKind.Movies, vm.Kind);
    }

    [Fact]
    public void AKidMakesNothing()
    {
        var (vm, _, _, _) = New(me: KidMe());
        vm.Name = "Marvel";

        Assert.False(vm.CanSave);
    }
}
