using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.StationKit;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Playlists;

public class AddToPlaylistViewModelTests
{
    private sealed record Rig(AddToPlaylistViewModel Vm, SignedIn SignedIn, FakeServer Server, Guid Title, Guid[] Lists);

    private static async Task<Rig> Open(bool collection = false, Guid? edition = null, Me? me = null, int editions = 1)
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(me ?? AdultMe());
        var lists = new Guid[5];
        var title = Guid.Empty;
        await Seed(signedIn.Sync.Replica, db =>
        {
            var held = SeedTitle(db, "Held");
            title = SeedTitle(db, "Alien");
            for (var e = 1; e < editions; e++)
            {
                var (extra, file) = (Guid.CreateVersion7(), Guid.CreateVersion7());
                db.Execute("INSERT INTO edition (id, item_id, tag, runtime_ms) VALUES (?1, ?2, 'Extended', 8280000)", extra, title);
                db.Execute("INSERT INTO media_file (id) VALUES (?1)", file);
                db.Execute("INSERT INTO edition_file (edition_id, media_file_id) VALUES (?1, ?2)", extra, file);
            }
            if (editions > 1) db.Execute("UPDATE edition SET tag = 'Theatrical' WHERE item_id = ?1 AND tag IS NULL", title);
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Marvel')", P(60));
            lists[0] = SeedList(db, "Weekend", items: held);
            lists[1] = SeedList(db, "Shared read", owner: Kid);
            SeedShare(db, lists[1], Admin, "read");
            lists[2] = SeedList(db, "Shared write", owner: Kid);
            SeedShare(db, lists[2], Admin, "write");
            lists[3] = SeedList(db, "Rules", smart: true);
            lists[4] = SeedList(db, "Songs", "music");
        });
        return new(new AddToPlaylistViewModel(signedIn, PlaylistKind.Movies, collection ? null : title, collection ? P(60) : null, edition), signedIn, server, title, lists);
    }

    private static PlaylistChoice Weekend(AddToPlaylistViewModel vm) => vm.Playlists.Single(p => p.Name == "Weekend");

    private static List<(Guid? Item, Guid? Collection, Guid? Edition)> Entries(SignedIn signedIn, Guid playlist) =>
        signedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT item_id, collection_id, edition_id FROM playlist_entry WHERE playlist_id = ?1 ORDER BY rank",
            r => ((Guid?)ReplicaRows.Id(r, "item_id"), (Guid?)ReplicaRows.Id(r, "collection_id"), (Guid?)ReplicaRows.Id(r, "edition_id")), playlist)).GetAwaiter().GetResult();

    [Fact]
    public async Task ListsOnlyThePlaylistsOfTheKindThePersonMayAddTo()
    {
        var rig = await Open();
        await rig.Vm.AppearAsync();
        Assert.Equal([("Shared write", "0 movies · 0m"), ("Weekend", "1 movie · 1h 40m")], rig.Vm.Playlists.Select(p => (p.Name, p.Summary)));
        Assert.Empty(rig.Server.Requests);
    }

    [Fact]
    public async Task AKidHasNothingToAddTo()
    {
        var rig = await Open(me: KidMe());
        await rig.Vm.AppearAsync();
        Assert.Empty(rig.Vm.Playlists);
    }

    [Fact]
    public async Task AddingQueuesTheTitleAfterTheLastEntryAndSaysWhere()
    {
        var rig = await Open();
        await rig.Vm.AppearAsync();

        await rig.Vm.AddCommand.ExecuteAsync(Weekend(rig.Vm));

        Assert.Equal(rig.Title, Entries(rig.SignedIn, rig.Lists[0])[^1].Item);
        Assert.Equal(2, Entries(rig.SignedIn, rig.Lists[0]).Count);
        Assert.Equal((true, "Added to Weekend", null), (rig.Vm.IsDone, rig.Vm.Message, rig.Vm.AddError));
    }

    [Fact]
    public async Task ACollectionIsAddedAsOneEntry()
    {
        var rig = await Open(collection: true);
        await rig.Vm.AppearAsync();
        await rig.Vm.AddCommand.ExecuteAsync(Weekend(rig.Vm));
        Assert.Equal((null, P(60), null), Entries(rig.SignedIn, rig.Lists[0])[^1]);
    }

    [Fact]
    public async Task ASelectionIsAddedEachInItsOrderAfterTheLastEntryInItsDefaultEdition()
    {
        var rig = await Open();
        Guid first = default, second = default;
        await Seed(rig.SignedIn.Sync.Replica, db =>
        {
            first = SeedTitle(db, "Bravo");
            second = SeedTitle(db, "Charlie");
        });
        var vm = new AddToPlaylistViewModel(rig.SignedIn, new AddTarget(PlaylistKind.Movies, ItemIds: [second, first, rig.Title]));
        await vm.AppearAsync();

        await vm.AddCommand.ExecuteAsync(Weekend(vm));

        var added = Entries(rig.SignedIn, rig.Lists[0]).Skip(1).ToList();
        Assert.Equal([second, first, rig.Title], added.Select(e => e.Item));
        Assert.All(added, e => Assert.NotNull(e.Edition));
        Assert.Equal((true, "Added to Weekend", null), (vm.IsDone, vm.Message, vm.AddError));
    }

    [Fact]
    public async Task ASelectionWithAnItemThePlaylistDoesNotHoldAddsNothing()
    {
        var rig = await Open();
        Guid show = default;
        await Seed(rig.SignedIn.Sync.Replica, db => show = SeedTitle(db, "Severance", "show"));
        var vm = new AddToPlaylistViewModel(rig.SignedIn, new AddTarget(PlaylistKind.Movies, ItemIds: [rig.Title, show]));
        await vm.AppearAsync();

        await vm.AddCommand.ExecuteAsync(Weekend(vm));

        Assert.Equal(("The item does not belong in this kind of playlist.", false), (vm.AddError, vm.IsDone));
        Assert.Single(Entries(rig.SignedIn, rig.Lists[0]));
    }

    [Fact]
    public async Task AChosenEditionIsKept()
    {
        var rig = await Open(editions: 2);
        var edition = await rig.SignedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT id FROM edition WHERE item_id = ?1 AND tag = 'Extended'", r => ReplicaRows.Id(r, "id")!.Value, rig.Title).Single());
        var vm = new AddToPlaylistViewModel(rig.SignedIn, PlaylistKind.Movies, rig.Title, null, edition);
        await vm.AppearAsync();
        await vm.AddCommand.ExecuteAsync(Weekend(vm));
        Assert.Equal((rig.Title, null, edition), Entries(rig.SignedIn, rig.Lists[0])[^1]);
    }

    [Fact]
    public async Task ARefusedAddSaysWhyAndStaysOpen()
    {
        var rig = await Open();
        await Seed(rig.SignedIn.Sync.Replica, db => db.Execute("UPDATE item SET kind = 'episode' WHERE id = ?1", rig.Title));
        await rig.Vm.AppearAsync();
        await rig.Vm.AddCommand.ExecuteAsync(Weekend(rig.Vm));
        Assert.Equal(("The item does not belong in this kind of playlist.", false), (rig.Vm.AddError, rig.Vm.IsDone));
        Assert.Single(Entries(rig.SignedIn, rig.Lists[0]));
    }

    [Fact]
    public async Task ANewPlaylistIsMadeThenTheTitleIsAddedToIt()
    {
        var rig = await Open();
        await rig.Vm.AppearAsync();
        Assert.False(rig.Vm.CreateCommand.CanExecute(null));
        rig.Vm.NewName = "  Friday ";
        Assert.True(rig.Vm.CreateCommand.CanExecute(null));

        await rig.Vm.CreateCommand.ExecuteAsync(null);

        var made = await rig.SignedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT id FROM playlist WHERE name = 'Friday' AND kind = 'movies'", r => ReplicaRows.Id(r, "id")!.Value).Single());
        Assert.Equal(rig.Title, Assert.Single(Entries(rig.SignedIn, made)).Item);
        Assert.Equal((true, "Added to Friday"), (rig.Vm.IsDone, rig.Vm.Message));
    }

    [Fact]
    public async Task ATitleOfSeveralEditionsAsksWhichThenAddsThatOne()
    {
        var rig = await Open(editions: 2);
        await rig.Vm.AppearAsync();
        await rig.Vm.AddCommand.ExecuteAsync(Weekend(rig.Vm));
        Assert.Equal((true, false, null), (rig.Vm.AsksEdition, rig.Vm.IsDone, rig.Vm.AddError));
        Assert.Equal(["Extended · 2h 18m", "Theatrical · 1h 40m"], rig.Vm.Editions.Select(e => e.Label).Order());
        Assert.Single(Entries(rig.SignedIn, rig.Lists[0]));

        var extended = rig.Vm.Editions.Single(e => e.Label.StartsWith("Extended"));
        await rig.Vm.ChooseEditionCommand.ExecuteAsync(extended);

        Assert.Equal(extended.Id, Entries(rig.SignedIn, rig.Lists[0])[^1].Edition);
        Assert.Equal((false, true, "Added to Weekend"), (rig.Vm.AsksEdition, rig.Vm.IsDone, rig.Vm.Message));
    }

    [Fact]
    public async Task APlaylistsTitlesGoInAsOneBatchWithoutItsCollections()
    {
        var rig = await Open();
        Guid source = default;
        await Seed(rig.SignedIn.Sync.Replica, db =>
        {
            source = SeedList(db, "Source", items: [SeedTitle(db, "A"), SeedTitle(db, "B")]);
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Set')", P(61));
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, collection_id, rank, added_at) VALUES (?1, ?2, ?3, 'a5', 1)", Guid.CreateVersion7(), source, P(61));
        });
        var vm = new AddToPlaylistViewModel(rig.SignedIn, new AddTarget(PlaylistKind.Movies, PlaylistId: source));
        await vm.AppearAsync();

        await vm.AddCommand.ExecuteAsync(vm.Playlists.Single(p => p.Name == "Weekend"));

        var added = Entries(rig.SignedIn, rig.Lists[0]).Skip(1).ToList();
        Assert.Equal(2, added.Count);
        Assert.All(added, e => Assert.Null(e.Collection));
        Assert.Equal((true, "Added to Weekend"), (vm.IsDone, vm.Message));
    }
}
