using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.PlaylistActionsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Playlists;

/// <summary>The playlist screens over a replica seeded with the admin's playlist: they read it with no request, and write through the queue.</summary>
public class PlaylistReplicaTests
{
    private static Me Adult() => new() { ActiveProfileId = Admin, Profiles = [new Account { Id = Admin, Kind = AccountKind.Adult }, new Account { Id = Kid, Kind = AccountKind.Kid }] };

    private static async Task<(FakeServer Server, SignedIn SignedIn)> Seeded()
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(Adult());
        await SeedList(signedIn.Sync.Replica);
        return (server, signedIn);
    }

    private static Task<List<string>> Entries(SignedIn signedIn) =>
        signedIn.Sync.Replica.ReadAsync(db => PlaylistRows.Entries(db, Admin, List).Select(e => e.Id.ToString()!).ToList());

    [Fact]
    public async Task PlaylistsAreListedFromTheReplicaWithNoRequest()
    {
        var (server, signedIn) = await Seeded();
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());

        await vm.AppearAsync();

        var tile = Assert.Single(vm.Movies);
        Assert.Equal(("Weekend", new PlaylistRoute(List)), (tile.Card.Title, tile.Card.Route));
        Assert.Empty(vm.Tv);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task CreatingQueuesTheTrimmedNameAndShowsTheNewPlaylistAtOnce()
    {
        var (_, signedIn) = await Seeded();
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());
        await vm.AppearAsync();

        Assert.False(await vm.CreateAsync(PlaylistKind.Tv, "   "));
        Assert.True(await vm.CreateAsync(PlaylistKind.Tv, "  Lost  "));

        Assert.Equal("Lost", Assert.Single(vm.Tv).Card.Title);
        Assert.Equal(1, await signedIn.Sync.Replica.ReadAsync(db => db.Long("SELECT count(*) FROM playlist WHERE name = 'Lost' AND kind = 'tv'")));
    }

    [Fact]
    public async Task OnlyAnAdultMakesPlaylists()
    {
        var server = new FakeServer();
        var kid = new Me { ActiveProfileId = Kid, Profiles = [new Account { Id = Kid, Kind = AccountKind.Kid }] };
        Assert.False(new PlaylistsViewModel(server.SignIn(kid), new PlaylistsRoute()).CanCreate);
        Assert.True(new PlaylistsViewModel(server.SignIn(Adult()), new PlaylistsRoute()).CanCreate);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task APlaylistOpensFromTheReplicaAndRemovesAnEntryAtOnce()
    {
        var (server, signedIn) = await Seeded();
        // The place is the one read that still asks the server; it has none here.
        server.Json("GET", $"/profiles/{Admin}/playlists/{List}/progress", """{"code":"not_found","message":"none"}""", 404);
        var vm = new PlaylistViewModel(signedIn, new PlaylistRoute(List));

        await vm.AppearAsync();

        Assert.Equal(("Weekend", true, true), (vm.Name, vm.CanManage, vm.CanEditEntries));
        var row = Assert.Single(vm.Entries);
        await vm.RemoveEntryCommand.ExecuteAsync(row);

        Assert.Empty(vm.Entries);
        Assert.Empty(await Entries(signedIn));
    }

    [Fact]
    public async Task AReadOnlyPlaylistCannotBeEdited()
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(Adult());
        await SeedList(signedIn.Sync.Replica, owner: Kid);
        await Seed(signedIn.Sync.Replica, db => db.Execute("INSERT INTO playlist_share (playlist_id, account_id, access) VALUES (?1, ?2, 'read')", List, Admin));
        server.Json("GET", $"/profiles/{Admin}/playlists/{List}/progress", """{"code":"not_found","message":"none"}""", 404);
        var vm = new PlaylistViewModel(signedIn, new PlaylistRoute(List));

        await vm.AppearAsync();

        Assert.Equal(("Weekend", false, false), (vm.Name, vm.CanManage, vm.CanEditEntries));
    }

    [Fact]
    public async Task AddingToAPlaylistQueuesTheEntryAfterTheLast()
    {
        var (_, signedIn) = await Seeded();
        var movie = Guid.CreateVersion7();
        await Seed(signedIn.Sync.Replica, db => db.Execute("INSERT INTO item (id, library_id, kind, parsed_title) SELECT ?1, library_id, 'movie', 'Second' FROM item WHERE id = ?2", movie, Started));
        var vm = new AddToPlaylistViewModel(signedIn, PlaylistKind.Movies, itemId: movie);

        await vm.AppearAsync();
        var choice = Assert.Single(vm.Playlists);
        await vm.AddCommand.ExecuteAsync(choice);

        Assert.True(vm.IsDone, vm.AddError);
        Assert.Equal([Started, movie], await signedIn.Sync.Replica.ReadAsync(db => PlaylistRows.Entries(db, Admin, List).Select(e => e.ItemId!.Value).ToList()));
    }

    [Fact]
    public async Task AnItemOfAnotherKindIsRefusedAndAddsNothing()
    {
        var (_, signedIn) = await Seeded();
        var vm = new AddToPlaylistViewModel(signedIn, PlaylistKind.Music, itemId: Watched);
        await Seed(signedIn.Sync.Replica, db => db.Execute("UPDATE playlist SET kind = 'music' WHERE id = ?1", List));

        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(Assert.Single(vm.Playlists));

        Assert.False(vm.IsDone);
        Assert.Equal("The item does not belong in this kind of playlist.", vm.AddError);
        Assert.Single(await Entries(signedIn));
    }

    [Fact]
    public async Task SharesAreReadFromTheReplicaAndChangedThroughTheQueue()
    {
        var (_, signedIn) = await Seeded();
        await Seed(signedIn.Sync.Replica, db => db.Execute("INSERT INTO playlist_share (playlist_id, account_id, access, created_at) VALUES (?1, ?2, 'read', 1)", List, Kid));
        var vm = new PlaylistSharesViewModel(signedIn, List, "Weekend");

        await vm.AppearAsync();
        var row = Assert.Single(vm.People, p => p.Id == Kid);
        await vm.SetAccessAsync(row, PlaylistShareAccess.Write);

        Assert.Equal("write", await signedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT access FROM playlist_share WHERE playlist_id = ?1", r => r.GetString(0), List).Single()));
    }
}
