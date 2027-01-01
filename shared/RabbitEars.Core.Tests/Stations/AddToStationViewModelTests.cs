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
    private static readonly string Entries = $"/profiles/{SyncKit.Admin}/playlists/{{id}}/entries";

    private static async Task<(AddToStationViewModel Vm, FakeServer Server, Guid[] Stations, SignedIn SignedIn)> Open(Guid? item = null, Guid? collection = null, Guid? edition = null, Me? me = null)
    {
        var server = new FakeServer()
            .Json("POST", Entries, Entry(1, "Alien"), 201);
        var signedIn = server.SignIn(me ?? AdultMe());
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

    private static JsonElement Body(FakeServer server) => JsonDocument.Parse(server.Sent("POST", Entries)[^1].Body!).RootElement;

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
        var (vm, server, stations, _) = await Open(edition: P(901));
        await vm.AppearAsync();

        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);

        var sent = Assert.Single(server.Sent("POST", Entries));
        Assert.Contains(vm.Stations[0].PlaylistId.ToString(), sent.Path);
        Assert.Equal((Id(50), Id(901)), (Body(server).GetProperty("itemId").GetString(), Body(server).GetProperty("editionId").GetString()));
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
        var (vm, server, _, _) = await Open(collection: P(60));
        await vm.AppearAsync();

        await vm.AddCommand.ExecuteAsync(vm.Stations[1]);

        Assert.Equal((Id(60), false), (Body(server).GetProperty("collectionId").GetString(), Body(server).TryGetProperty("itemId", out _)));
    }

    [Fact]
    public async Task ARefusedAddSaysWhyAndAsksNothing()
    {
        var (vm, server, _, _) = await Open();
        server.On("POST", Entries, _ => FakeServer.Refusal(400, "wrong_kind", "The item does not belong in this kind of playlist."));
        await vm.AppearAsync();

        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);

        Assert.Equal(("The item does not belong in this kind of playlist.", false, false), (vm.AddError, vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task ATitleOfSeveralEditionsAsksWhichThenAddsThatOneAndAsksToReschedule()
    {
        var (vm, server, _, _) = await Open();
        var calls = 0;
        server.On("POST", Entries, _ => ++calls == 1
            ? FakeServer.Answer(400, """{"code":"bad_request","message":"Choose an edition.","fields":[{"field":"editionId","message":"Choose an edition."}]}""")
            : FakeServer.Answer(201, Entry(1, "Alien")));
        server.Json("GET", "/items/{id}", $$"""{"id":"{{Id(50)}}","kind":"movie","editions":[{"id":"{{Id(901)}}","name":"Theatrical","runtimeMs":6000000,"copies":[{"quality":"1080p"}]},{"id":"{{Id(902)}}","name":"Extended","runtimeMs":8280000,"copies":[{"quality":"4K"},{"quality":"1080p"}]}]}""");
        await vm.AppearAsync();

        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);
        Assert.Equal((true, false, null), (vm.AsksEdition, vm.AsksReschedule, vm.AddError));
        Assert.Equal(["Theatrical · 1h 40m · 1080p", "Extended · 2h 18m · 4K, 1080p"], vm.Editions.Select(e => e.Label));

        await vm.ChooseEditionCommand.ExecuteAsync(vm.Editions[1]);
        Assert.Equal(Id(902), Body(server).GetProperty("editionId").GetString());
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
