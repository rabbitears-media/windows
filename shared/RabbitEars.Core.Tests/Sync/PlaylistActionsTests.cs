using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>The playlist writes: each applied to the replica and queued as the request the server replays.</summary>
public class PlaylistActionsTests
{
    private static readonly ManualTime Time = new(new DateTimeOffset(2027, 1, 3, 0, 0, 0, TimeSpan.Zero));

    internal static readonly Guid List = Guid.Parse("01a2cbfa-7000-7000-8000-000000000001");

    private static ActionQueue Queue(Replica replica) =>
        new(replica, new FakeServer().Connect(), null, null, () => Task.Delay(Timeout.Infinite), Time);

    /// <summary>A movies playlist the admin owns holding the started item.</summary>
    internal static Task SeedList(Replica replica, Guid? owner = null) => Seed(replica, db =>
    {
        db.Execute("INSERT INTO playlist (id, account_id, owner_id, name, kind, station_owned, created_at, modified_at) VALUES (?1, ?2, ?2, 'Weekend', 'movies', 0, 1, 1)", List, owner ?? Admin);
        db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, 'a0', 1)", Guid.CreateVersion7(), List, Started);
    });

    private static JsonElement Body(string? body) => JsonDocument.Parse(body!).RootElement;

    [Fact]
    public async Task CreatingMakesTheListAtOnceAndQueuesItUnderItsClientId()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var heard = Heard(replica);
        var id = Guid.CreateVersion7();

        await Queue(replica).CreatePlaylistAsync(Admin, id, "Friday", PlaylistKind.Tv);

        var listed = Assert.Single(await replica.ReadAsync(db => PlaylistRows.Listing(db, Admin)));
        Assert.Equal((id, "Friday", PlaylistKind.Tv, PlaylistAccess.Owner), (listed.Id, listed.Name, listed.Kind, listed.Access));
        var (operation, method, path, body) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("createPlaylist", "POST", $"/profiles/{Admin}/playlists"), (operation, method, path));
        Assert.Equal((id, "Friday", "tv"), (Body(body).GetProperty("id").GetGuid(), Body(body).GetProperty("name").GetString(), Body(body).GetProperty("kind").GetString()));
        var change = Assert.Single(heard);
        Assert.Equal(ReplicaGroup.Playlists, change.Group);
        Assert.True(change.Names("playlist", new RowKey(id)));
    }

    [Fact]
    public async Task RenamingAndDeletingChangeTheListAtOnce()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        await SeedList(replica);
        var queue = Queue(replica);

        await queue.RenamePlaylistAsync(Admin, List, "Sunday", PlaylistKind.Movies);
        Assert.Equal("Sunday", Assert.Single(await replica.ReadAsync(db => PlaylistRows.Listing(db, Admin))).Name);
        await queue.DeletePlaylistAsync(Admin, List);

        Assert.Empty(await replica.ReadAsync(db => PlaylistRows.Listing(db, Admin)));
        Assert.Equal([("replacePlaylist", "PUT"), ("deletePlaylist", "DELETE")], Queued(scratch.Folder).Select(q => (q.Operation, q.Method)));
        Assert.All(Queued(scratch.Folder), q => Assert.Equal($"/profiles/{Admin}/playlists/{List}", q.Path));
    }

    [Fact]
    public async Task ADeleteWhileAStationPlaysTheListIsRefusedAndQueuesNothing()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        await SeedList(replica);
        await Seed(replica, db => db.Execute("INSERT INTO station (id, account_id, owner_id, playlist_id, name) VALUES (?1, ?2, ?2, ?3, 'Late')", Guid.CreateVersion7(), Admin, List));

        var refusal = await Assert.ThrowsAsync<PlaylistRefusalException>(() => Queue(replica).DeletePlaylistAsync(Admin, List));

        Assert.Equal(PlaylistRefusalException.Played.Message, refusal.Message);
        Assert.Empty(Queued(scratch.Folder));
        Assert.Single(await replica.ReadAsync(db => PlaylistRows.Listing(db, Admin)));
    }

    [Fact]
    public async Task EntriesAreAddedRankedAfterTheLastMovedBetweenAndRemoved()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        await SeedList(replica);
        var queue = Queue(replica);
        var first = await replica.ReadAsync(db => PlaylistRows.Entries(db, Admin, List));
        var second = Guid.CreateVersion7();

        await queue.AddPlaylistEntryAsync(Admin, List, new PlaylistEntryInput { Id = second, ItemId = Watched, Rank = await replica.ReadAsync(db => PlaylistRows.RankAt(db, List, null, int.MaxValue)) });

        var added = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("addPlaylistEntry", $"/profiles/{Admin}/playlists/{List}/entries"), (added.Operation, added.Path));
        Assert.Equal(("a1", Watched), (Body(added.Body).GetProperty("rank").GetString(), Body(added.Body).GetProperty("itemId").GetGuid()));
        Assert.Equal([Started, Watched], (await replica.ReadAsync(db => PlaylistRows.Entries(db, Admin, List))).Select(e => e.ItemId!.Value));

        await queue.RankPlaylistEntryAsync(Admin, List, second, Watched, null, "Zz");
        Assert.Equal([Watched, Started], (await replica.ReadAsync(db => PlaylistRows.Entries(db, Admin, List))).Select(e => e.ItemId!.Value));

        await queue.RemovePlaylistEntryAsync(Admin, List, first[0].Id!.Value);
        Assert.Equal([Watched], (await replica.ReadAsync(db => PlaylistRows.Entries(db, Admin, List))).Select(e => e.ItemId!.Value));
        Assert.Equal(["addPlaylistEntry", "replacePlaylistEntry", "removePlaylistEntry"], Queued(scratch.Folder).Select(q => q.Operation));
    }

    [Fact]
    public async Task SharingGrantsChangesAndWithdrawsAccess()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        await SeedList(replica);
        var queue = Queue(replica);

        await queue.SharePlaylistAsync(Admin, List, Kid, null, PlaylistShareAccess.Read);
        await queue.SharePlaylistAsync(Admin, List, Kid, PlaylistShareAccess.Read, PlaylistShareAccess.Write);
        Assert.Equal("write", await replica.ReadAsync(db => db.Rows("SELECT access FROM playlist_share WHERE playlist_id = ?1 AND account_id = ?2", r => r.GetString(0), List, Kid).Single()));
        await queue.SharePlaylistAsync(Admin, List, Kid, PlaylistShareAccess.Write, null);

        Assert.Equal(0, await replica.ReadAsync(db => db.Long("SELECT count(*) FROM playlist_share WHERE playlist_id = ?1", List)));
        Assert.Equal([("createPlaylistShare", "POST"), ("replacePlaylistShare", "PUT"), ("deletePlaylistShare", "DELETE")], Queued(scratch.Folder).Select(q => (q.Operation, q.Method)));
    }
}
