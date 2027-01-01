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

public class AddToStationViewModelTests
{
    private static async Task<(AddToStationViewModel Vm, FakeServer Server, Guid[] Stations, SignedIn SignedIn)> Open(Guid? item = null, Guid? collection = null, Guid? edition = null, Me? me = null, int editions = 1)
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(me ?? AdultMe());
        SeedTitle(signedIn, editions: editions);
        var stations = new Guid[4];
        await WriteAsync(signedIn, (db, changes) =>
        {
            stations[0] = Station(db, changes, "Friday Frights");
            stations[1] = Station(db, changes, "Household", visibility: "household");
            Station(db, changes, "Someone else's", owner: SyncKit.Kid, visibility: "server");
            Station(db, changes, "Sitcoms", "tv");
            var rules = Station(db, changes, "Rules");
            db.Execute("INSERT INTO smart_list (id, playlist_id, created_at) SELECT ?1, playlist_id, 1 FROM station WHERE id = ?2", Guid.CreateVersion7(), rules);
        });
        return (new AddToStationViewModel(signedIn, PlaylistKind.Movies, item ?? (collection is null ? P(50) : null), collection, edition), server, stations, signedIn);
    }

    [Fact]
    public async Task ListsOnlyThePersonsOwnStationsOfTheKindThatTakeATitleByHand()
    {
        var (vm, server, stations, _) = await Open();

        await vm.AppearAsync();

        Assert.Equal([("Friday Frights", "Private"), ("Household", "Household")], vm.Stations.Select(s => (s.Name, s.VisibilityLabel)));
        Assert.Equal(stations[0], vm.Stations[0].Id);
        Assert.Empty(server.Sent("GET", "/stations"));
    }

    [Fact]
    public async Task AKidOwnsNoStationsAndReadsNone()
    {
        var (vm, _, _, _) = await Open(me: KidMe());

        await vm.AppearAsync();

        Assert.Empty(vm.Stations);
    }

    [Fact]
    public async Task AddingPutsTheTitleInTheStationsOwnPlaylistThenAsksToReschedule()
    {
        var (vm, _, stations, signedIn) = await Open(edition: P(901));
        await vm.AppearAsync();

        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);

        Assert.Equal((P(50), null, P(901)), Assert.Single(Added(signedIn)));
        Assert.Equal((true, false, "Added to Friday Frights"), (vm.AsksReschedule, vm.IsDone, vm.Message));
        Assert.Equal(stations[0], vm.Stations[0].Id);
    }

    private static IEnumerable<JsonElement> Actions(FakeServer server, string operation) =>
        server.Sent("POST", "/sync/actions").SelectMany(s => s.Json.GetProperty("actions").EnumerateArray()).Where(a => a.GetProperty("operationId").GetString() == operation);

    [Fact]
    public async Task ANowAnswerQueuesTheReschedule()
    {
        var (vm, server, stations, signedIn) = await Open();
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);

        await vm.RescheduleNowCommand.ExecuteAsync(null);
        await signedIn.Sync.Queue.FlushAsync();

        var queued = Assert.Single(Actions(server, "rescheduleStation"));
        Assert.Equal(($"/stations/{stations[0]}/reschedule", "POST"), (queued.GetProperty("path").GetString(), queued.GetProperty("method").GetString()));
        Assert.Equal((false, true), (vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task LaterLeavesTheScheduleAlone()
    {
        var (vm, server, _, signedIn) = await Open();
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);

        vm.RescheduleLaterCommand.Execute(null);
        await signedIn.Sync.Queue.FlushAsync();

        Assert.Empty(Actions(server, "rescheduleStation"));
        Assert.Equal((false, true), (vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task ACollectionGoesInByItsId()
    {
        var (vm, _, _, signedIn) = await Open(collection: P(60));
        await vm.AppearAsync();

        await vm.AddCommand.ExecuteAsync(vm.Stations[1]);

        Assert.Equal((null, P(60), null), Assert.Single(Added(signedIn)));
    }

    [Fact]
    public async Task ARefusedAddSaysWhyAndAsksNothing()
    {
        var (vm, _, _, signedIn) = await Open();
        await WriteAsync(signedIn, (db, _) => db.Execute("UPDATE item SET kind = 'episode' WHERE id = ?1", P(50)));
        await vm.AppearAsync();

        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);

        Assert.Equal(("The item does not belong in this kind of playlist.", false, false), (vm.AddError, vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task ATitleOfSeveralEditionsAsksWhichThenAddsThatOneAndAsksToReschedule()
    {
        var (vm, _, _, signedIn) = await Open(editions: 2);
        await vm.AppearAsync();

        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);
        Assert.Equal((true, false, null), (vm.AsksEdition, vm.AsksReschedule, vm.AddError));
        Assert.Equal(2, vm.Editions.Count);
        Assert.Contains("Theatrical", vm.Editions[0].Label);

        await vm.ChooseEditionCommand.ExecuteAsync(vm.Editions[1]);
        Assert.Equal(P(902), Assert.Single(Added(signedIn)).Edition);
        Assert.Equal((false, true), (vm.AsksEdition, vm.AsksReschedule));
    }

    [Fact]
    public async Task ANewStationOpensTheEditorMadeForTheTitle()
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(AdultMe());
        var trail = new Trail(signedIn);

        new AddToStationViewModel(signedIn, PlaylistKind.Movies, P(50), editionId: P(901)).NewStationCommand.Execute(null);

        Assert.Equal(new StationEditRoute(null, new AddTarget(PlaylistKind.Movies, P(50), EditionId: P(901))), Assert.Single(trail.Routes));
        await Task.CompletedTask;
    }
}
