using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>What the replica's followers hear of watch changes while an item plays on this device.</summary>
public class PlaybackEchoTests
{
    private static Task Changed(Replica replica, params (Guid Profile, Guid Item)[] states) => replica.WriteAsync(_ =>
    {
        var changes = new ReplicaChanges();
        foreach (var (profile, item) in states) changes.Add("watch_state", new RowKey(profile, item));
        return (0, changes);
    });

    private static Task Progressed(Replica replica, Guid playlist) => replica.WriteAsync(_ =>
    {
        var changes = new ReplicaChanges();
        changes.Add("playlist_progress", new RowKey(Admin, playlist));
        return (0, changes);
    });

    [Fact]
    public async Task ThePlayingItemsReportsPassUntilSettledAndOnceAfterThenWaitUntilItStops()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var heard = Heard(replica);

        replica.PlayingHere(Started, PlaybackEcho.SettledMs - 1);
        await Changed(replica, (Admin, Started));
        replica.PlayingHere(Started, PlaybackEcho.SettledMs);
        await Changed(replica, (Admin, Started));
        await Changed(replica, (Admin, Started));
        replica.PlayingHere(Started, PlaybackEcho.SettledMs + 10_000);
        await Changed(replica, (Admin, Started));
        Assert.Equal(2, heard.Count);

        // Another title's, several titles' and progress pass.
        await Changed(replica, (Admin, Watched));
        await Changed(replica, (Admin, Started), (Admin, Watched));
        await Progressed(replica, Guid.CreateVersion7());
        Assert.Equal(5, heard.Count);

        // A pause lets what waited through as one change.
        replica.PlayingHere(null);
        await Until(() => heard.Count == 6);
        var held = heard.Last();
        Assert.Equal(ReplicaGroup.Watched, held.Group);
        Assert.Equal([Started], held.Ids!);

        // Playing again, the first after settling passes once more.
        replica.PlayingHere(Started, PlaybackEcho.SettledMs);
        await Changed(replica, (Admin, Started));
        await Changed(replica, (Admin, Started));
        Assert.Equal(7, heard.Count);
    }

    [Fact]
    public async Task NothingHeldNothingComesBackAndEveryGroupChangedWholePasses()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var heard = Heard(replica);

        replica.PlayingHere(Started, PlaybackEcho.SettledMs);
        replica.Viewer = Kid;
        replica.PlayingHere(null);

        await Until(() => heard.Count == Enum.GetValues<ReplicaGroup>().Length);
        Assert.All(heard, c => Assert.Null(c.Rows));
    }
}
