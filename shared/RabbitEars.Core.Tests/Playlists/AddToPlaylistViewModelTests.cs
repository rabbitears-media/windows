using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Playlists;

public class AddToPlaylistViewModelTests
{
    private static readonly string[] Lists =
    [
        Playlist(1, "Weekend"),
        Playlist(2, "Shared read", access: "read"),
        Playlist(3, "Shared write", access: "write", count: 1),
        Playlist(4, "Rules", smart: true),
        Playlist(5, "Songs", "music"),
    ];

    private static (AddToPlaylistViewModel Vm, FakeServer Server) Open(Guid? item = null, Guid? collection = null, Guid? edition = null, Me? me = null)
    {
        var server = new FakeServer().Paged(Base, Lists).Json("POST", $"{Base}/{{id}}/entries", Entry(1, "Alien"), 201);
        return (new AddToPlaylistViewModel(server.SignIn(me ?? Adult()), PlaylistKind.Movies, item ?? (collection is null ? P(50) : null), collection, edition), server);
    }

    [Fact]
    public async Task ListsOnlyThePlaylistsOfTheKindThePersonMayAddTo()
    {
        var (vm, _) = Open();
        await vm.AppearAsync();
        Assert.Equal([("Weekend", "3 movies · 6h 10m"), ("Shared write", "1 movie · 6h 10m")], vm.Playlists.Select(p => (p.Name, p.Summary)));
    }

    [Fact]
    public async Task AKidHasNothingToAddTo()
    {
        var (vm, _) = Open(me: Kid());
        await vm.AppearAsync();
        Assert.Empty(vm.Playlists);
    }

    [Fact]
    public async Task AddingPostsTheTitleAndSaysWhere()
    {
        var (vm, server) = Open();
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Playlists[0]);
        var sent = Assert.Single(server.Sent("POST", $"{Base}/{{id}}/entries"));
        Assert.Contains(Id(1), sent.Path);
        Assert.Equal(Id(50), JsonDocument.Parse(sent.Body!).RootElement.GetProperty("itemId").GetString());
        Assert.Equal((true, "Added to Weekend", null), (vm.IsDone, vm.Message, vm.AddError));
    }

    [Fact]
    public async Task ACollectionIsAddedAsOneEntryAndAChosenEditionIsSent()
    {
        var (vm, server) = Open(collection: P(60), edition: P(901));
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Playlists[0]);
        var body = JsonDocument.Parse(Assert.Single(server.Sent("POST", $"{Base}/{{id}}/entries")).Body!).RootElement;
        Assert.Equal((Id(60), Id(901), false), (body.GetProperty("collectionId").GetString(), body.GetProperty("editionId").GetString(), body.TryGetProperty("itemId", out _)));
    }

    [Fact]
    public async Task ARefusedAddSaysWhyAndStaysOpen()
    {
        var (vm, server) = Open();
        server.On("POST", $"{Base}/{{id}}/entries", _ => FakeServer.Refusal(400, "wrong_kind", "The item does not belong in this kind of playlist."));
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Playlists[0]);
        Assert.Equal(("The item does not belong in this kind of playlist.", false), (vm.AddError, vm.IsDone));
    }

    [Fact]
    public async Task ANewPlaylistIsMadeThenTheTitleIsAddedToIt()
    {
        var (vm, server) = Open();
        server.Json("POST", Base, Playlist(9, "Friday"), 201);
        await vm.AppearAsync();
        Assert.False(vm.CreateCommand.CanExecute(null));
        vm.NewName = "  Friday ";
        Assert.True(vm.CreateCommand.CanExecute(null));
        await vm.CreateCommand.ExecuteAsync(null);
        Assert.Equal("Friday", JsonDocument.Parse(Assert.Single(server.Sent("POST", Base)).Body!).RootElement.GetProperty("name").GetString());
        Assert.Contains(Id(9), Assert.Single(server.Sent("POST", $"{Base}/{{id}}/entries")).Path);
        Assert.Equal((true, "Added to Friday"), (vm.IsDone, vm.Message));
    }

    [Fact]
    public async Task ATitleOfSeveralEditionsAsksWhichThenAddsThatOne()
    {
        var (vm, server) = Open();
        var calls = 0;
        server.On("POST", $"{Base}/{{id}}/entries", _ => ++calls == 1
            ? FakeServer.Answer(400, """{"code":"bad_request","message":"Choose an edition.","fields":[{"field":"editionId","message":"Choose an edition."}]}""")
            : FakeServer.Answer(201, Entry(1, "Alien")));
        server.Json("GET", "/items/{id}", $$"""{"id":"{{Id(50)}}","kind":"movie","editions":[{"id":"{{Id(901)}}","name":"Theatrical","runtimeMs":6000000,"copies":[{"quality":"1080p"}]},{"id":"{{Id(902)}}","name":"Extended","runtimeMs":8280000,"copies":[{"quality":"4K"},{"quality":"1080p"},{"quality":"4K"}]}]}""");
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Playlists[0]);
        Assert.Equal((true, false, null), (vm.AsksEdition, vm.IsDone, vm.AddError));
        Assert.Equal(["Theatrical · 1h 40m · 1080p", "Extended · 2h 18m · 4K, 1080p"], vm.Editions.Select(e => e.Label));

        await vm.ChooseEditionCommand.ExecuteAsync(vm.Editions[1]);
        var last = JsonDocument.Parse(server.Sent("POST", $"{Base}/{{id}}/entries")[^1].Body!).RootElement;
        Assert.Equal(Id(902), last.GetProperty("editionId").GetString());
        Assert.Equal((false, true, "Added to Weekend"), (vm.AsksEdition, vm.IsDone, vm.Message));
    }

    [Fact]
    public async Task APlaylistsTitlesGoInAsOneBatchWithoutItsCollections()
    {
        var collection = "{\"id\":\"" + Id(1004) + "\",\"kind\":\"collection\",\"collectionId\":\"" + Id(4) + "\",\"itemCount\":2}";
        var server = new FakeServer().Paged(Base, Lists)
            .Paged($"{Base}/{Id(8)}/entries", [Entry(1, "Alien"), collection, Entry(2, "Brazil")])
            .On("POST", $"{Base}/{{id}}/entries/batch", _ => FakeServer.Answer(204));
        var vm = new AddToPlaylistViewModel(server.SignIn(Adult()), new AddTarget(PlaylistKind.Movies, PlaylistId: P(8)));
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(vm.Playlists[0]);
        var sent = Assert.Single(server.Sent("POST", $"{Base}/{{id}}/entries/batch"));
        Assert.Contains(Id(1), sent.Path);
        Assert.Equal([Id(1), Id(2)], sent.Json.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("itemId").GetString()));
        Assert.Empty(server.Sent("POST", $"{Base}/{{id}}/entries"));
        Assert.Equal((true, "Added to Weekend"), (vm.IsDone, vm.Message));
    }
}
