using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Sync;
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

    private static (AddToStationViewModel Vm, FakeServer Server, SignedIn SignedIn) Open(Guid? item = null, Guid? collection = null, Guid? edition = null, Me? me = null, string[]? stations = null, int editions = 1)
    {
        var server = new FakeServer().Paged("/stations", stations ?? All)
            .On("POST", "/stations/{id}/reschedule", _ => FakeServer.Answer(204));
        var signedIn = server.SignIn(me ?? Adult());
        SeedStationPlaylists(signedIn, editions: editions);
        return (new AddToStationViewModel(signedIn, PlaylistKind.Movies, item ?? (collection is null ? P(50) : null), collection, edition), server, signedIn);
    }

    [Fact]
    public async Task ListsOnlyThePersonsOwnStationsOfTheKindThatTakeATitleByHand()
    {
        var (vm, _, _) = Open();
        await vm.AppearAsync();
        Assert.Equal([("Friday Frights", "Private"), ("Household", "Household")], vm.Stations.Select(s => (s.Name, s.VisibilityLabel)));
        Assert.Equal(P(501), vm.Stations[0].PlaylistId);
    }

    [Fact]
    public async Task AStationReadWithoutMineIsNotOffered()
    {
        var (vm, _, _) = Open(stations: [Station(1, "Old").Replace("\"mine\":true,", "")]);
        await vm.AppearAsync();
        Assert.Empty(vm.Stations);
    }

    [Fact]
    public async Task AKidOwnsNoStationsAndReadsNone()
    {
        var (vm, server, _) = Open(me: Kid());
        await vm.AppearAsync();
        Assert.Empty(vm.Stations);
        Assert.Empty(server.Sent("GET", "/stations"));
    }

    [Fact]
    public async Task AddingPutsTheTitleInTheStationsOwnPlaylistThenAsksToReschedule()
    {
        var (vm, server, signedIn) = Open(edition: P(901));
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);
        Assert.Equal((P(50), null, P(901)), Assert.Single(Added(signedIn, P(501))));
        Assert.Equal((true, false, "Added to Friday Frights"), (vm.AsksReschedule, vm.IsDone, vm.Message));

        await vm.RescheduleNowCommand.ExecuteAsync(null);
        Assert.Contains(Id(1), Assert.Single(server.Sent("POST", "/stations/{id}/reschedule")).Path);
        Assert.Equal((false, true), (vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task LaterLeavesTheScheduleAlone()
    {
        var (vm, server, signedIn) = Open(collection: P(60));
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Stations[1]);
        Assert.Equal((null, P(60), null), Assert.Single(Added(signedIn, P(505))));
        vm.RescheduleLaterCommand.Execute(null);
        Assert.Empty(server.Sent("POST", "/stations/{id}/reschedule"));
        Assert.Equal((false, true), (vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task ARefusedRescheduleSaysWhyAndStillAsks()
    {
        var (vm, server, _) = Open();
        server.On("POST", "/stations/{id}/reschedule", _ => FakeServer.Refusal(500, "internal", "Try again."));
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);
        await vm.RescheduleNowCommand.ExecuteAsync(null);
        Assert.Equal(("Try again.", true, false), (vm.AddError, vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task ARefusedAddSaysWhyAndAsksNothing()
    {
        var (vm, server, signedIn) = Open();
        await signedIn.Sync.Replica.WriteAsync(db =>
        {
            db.Execute("UPDATE item SET kind = 'episode' WHERE id = ?1", P(50));
            return (0, ReplicaChanges.None);
        });
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);
        Assert.Equal(("The item does not belong in this kind of playlist.", false, false), (vm.AddError, vm.AsksReschedule, vm.IsDone));
    }

    [Fact]
    public async Task ATitleOfSeveralEditionsAsksWhichThenAddsThatOneAndAsksToReschedule()
    {
        var (vm, server, signedIn) = Open(editions: 2);
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Stations[0]);
        Assert.Equal((true, false, null), (vm.AsksEdition, vm.AsksReschedule, vm.AddError));
        Assert.Equal(2, vm.Editions.Count);
        Assert.Contains("Theatrical", vm.Editions[0].Label);

        await vm.ChooseEditionCommand.ExecuteAsync(vm.Editions[1]);
        Assert.Equal(P(902), Assert.Single(Added(signedIn, P(501))).Edition);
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
