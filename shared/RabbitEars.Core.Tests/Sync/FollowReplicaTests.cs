using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

public class FollowReplicaTests
{
    /// <summary>A screen showing the admin's state of one item.</summary>
    private sealed class ItemScreen : ScreenViewModel
    {
        public ItemScreen(Replica replica) =>
            FollowReplica(replica, ReplicaGroup.Watched, c => c.Ids!.Contains(Started));

        public int Loads;

        protected override Task LoadAsync(CancellationToken cancel)
        {
            Interlocked.Increment(ref Loads);
            return Task.CompletedTask;
        }
    }

    private static Task Write(Replica replica, string table, params object[] key)
    {
        var changes = new ReplicaChanges();
        changes.Add(table, new RowKey(key));
        return replica.WriteAsync(_ => (0, changes));
    }

    [Fact]
    public async Task AScreenReloadsOnlyForAChangeToWhatItShowsAndNeverWhileHidden()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        using var screen = await Task.Run(() => new ItemScreen(replica));
        await screen.AppearAsync();

        await Write(replica, "watch_state", Admin, Watched);
        await Write(replica, "watch_state", Kid, Started);
        await Write(replica, "item", Started);
        Assert.Equal(1, screen.Loads);

        await Write(replica, "watch_state", Admin, Started);
        await Until(() => screen.Loads == 2);

        screen.Disappear();
        await Write(replica, "watch_state", Admin, Started);
        Assert.Equal(2, screen.Loads);
        await screen.AppearAsync();
        Assert.Equal(3, screen.Loads);
    }

    private sealed class PacedScreen : ScreenViewModel
    {
        public PacedScreen(Replica replica, TimeProvider time) =>
            FollowReplicaPaced(replica, ReplicaGroup.Watched, TimeSpan.FromSeconds(60), time);

        public int Loads;

        protected override Task LoadAsync(CancellationToken cancel)
        {
            Interlocked.Increment(ref Loads);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task APacedScreenReloadsAtOnceThenOnceForTheChangesOfTheNextGap()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var time = new ManualTime();
        using var screen = await Task.Run(() => new PacedScreen(replica, time));
        await screen.AppearAsync();

        await Write(replica, "watch_state", Admin, Started);
        await Until(() => screen.Loads == 2);
        await Write(replica, "watch_state", Admin, Watched);
        await Write(replica, "watch_state", Admin, Started);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(2, screen.Loads);

        time.Advance(TimeSpan.FromSeconds(60));
        await Until(() => screen.Loads == 3);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(3, screen.Loads);
    }
}
