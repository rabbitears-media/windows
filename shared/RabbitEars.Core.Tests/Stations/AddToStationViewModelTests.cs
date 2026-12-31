using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Stations;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Stations;

public class AddToStationViewModelTests
{
    private static readonly string[] All =
    [
        Station(1, "Friday Frights"),
        Station(2, "Someone else's", mine: false),
        Station(3, "Rules").Replace("\"smart\":false", "\"smart\":true"),
        Station(4, "Sitcoms", "tv"),
        Station(5, "Household").Replace("\"visibility\":\"private\"", "\"visibility\":\"household\""),
    ];

    private static (AddToStationViewModel Vm, FakeServer Server) Open(Guid? item = null, Guid? collection = null, Guid? edition = null, Me? me = null, string[]? stations = null)
    {
        var server = new FakeServer().Paged("/stations", stations ?? All)
            .Json("POST", $"{Base}/{{id}}/entries", Entry(1, "Alien"), 201)
            .On("POST", "/stations/{id}/reschedule", _ => FakeServer.Answer(204));
        return (new AddToStationViewModel(server.SignIn(me ?? Adult()), PlaylistKind.Movies, item ?? (collection is null ? P(50) : null), collection, edition), server);
    }

    private static JsonElement Body(FakeServer server) => JsonDocument.Parse(server.Sent("POST", $"{Base}/{{id}}/entries")[^1].Body!).RootElement;

    [Fact]
    public async Task ListsOnlyThePersonsOwnStationsOfTheKindThatTakeATitleByHand()
    {
        var (vm, _) = Open();
        await vm.AppearAsync();
        Assert.Equal([("Friday Frights", "Private"), ("Household", "Household")], vm.Stations.Select(s => (s.Name, s.VisibilityLabel)));
        Assert.Equal(P(501), vm.Stations[0].PlaylistId);
    }

    [Fact]
    public async Task AStationReadWithoutMineIsNotOffered()
    {
        var (vm, _) = Open(stations: [Station(1, "Old").Replace("\"mine\":true,", "")]);
        await vm.AppearAsync();
        Assert.Empty(vm.Stations);
    }

    [Fact]
    public async Task AKidOwnsNoStationsAndReadsNone()
    {
        var (vm, server) = Open(me: Kid());
        await vm.AppearAsync();
        Assert.Empty(vm.Stations);
        Assert.Empty(server.Sent("GET", "/stations"));
    }

    [Fact]
    public async Task AddingPutsTheTitleInTheStationsOwnPlaylistThenAsksToReschedule()
    {
        var (vm, server) = Open(edition: P(901));
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);
        var sent = Assert.Single(server.Sent("POST", $"{Base}/{{id}}/entries"));
        Assert.Contains(Id(501), sent.Path);
        Assert.Equal((Id(50), Id(901)), (Body(server).GetProperty("itemId").GetString(), Body(server).GetProperty("editionId").GetString()));
        Assert.Equal((true, false, "Added to Friday Frights"), (vm.AsksReschedule, vm.IsDone, vm.Message));

        await vm.RescheduleNowCommand.ExecuteAsync(null);
        Assert.Contains(Id(1), Assert.Single(server.Sent("POST", "/stations/{id}/reschedule")).Path);
        Assert.Equal((false, true), (vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task LaterLeavesTheScheduleAlone()
    {
        var (vm, server) = Open(collection: P(60));
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Stations[1]);
        Assert.Equal((Id(60), false), (Body(server).GetProperty("collectionId").GetString(), Body(server).TryGetProperty("itemId", out _)));
        vm.RescheduleLaterCommand.Execute(null);
        Assert.Empty(server.Sent("POST", "/stations/{id}/reschedule"));
        Assert.Equal((false, true), (vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task ARefusedRescheduleSaysWhyAndStillAsks()
    {
        var (vm, server) = Open();
        server.On("POST", "/stations/{id}/reschedule", _ => FakeServer.Refusal(500, "internal", "Try again."));
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);
        await vm.RescheduleNowCommand.ExecuteAsync(null);
        Assert.Equal(("Try again.", true, false), (vm.AddError, vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task ARefusedAddSaysWhyAndAsksNothing()
    {
        var (vm, server) = Open();
        server.On("POST", $"{Base}/{{id}}/entries", _ => FakeServer.Refusal(400, "wrong_kind", "The item does not belong in this kind of playlist."));
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);
        Assert.Equal(("The item does not belong in this kind of playlist.", false, false), (vm.AddError, vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task ATitleOfSeveralEditionsAsksWhichThenAddsThatOneAndAsksToReschedule()
    {
        var (vm, server) = Open();
        var calls = 0;
        server.On("POST", $"{Base}/{{id}}/entries", _ => ++calls == 1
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
    public void NewStationOpensTheEditorMadeForTheTitle()
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(Adult());
        var trail = new Trail(signedIn);
        new AddToStationViewModel(signedIn, PlaylistKind.Movies, P(50), editionId: P(901)).NewStationCommand.Execute(null);
        Assert.Equal(new StationEditRoute(null, new AddTarget(PlaylistKind.Movies, P(50), EditionId: P(901))), Assert.Single(trail.Routes));
    }
}
