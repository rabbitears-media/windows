using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Sync;

namespace RabbitEars.Core.Tests.Session;

public class ReplicaSessionTests
{
    public static TheoryData<string> Sets => [.. Contract.Sets];

    private static async Task<AppSession> BrowsingAsync(FakeServer server, IAppStore store, TimeProvider? time = null)
    {
        var session = Kit.Session(new Network().Serve(Kit.Https, server), store, time: time);
        await session.LaunchAsync(Kit.Cancel);
        await session.Sync!.Started;
        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Name == "Kit"));
        Assert.Equal(Phase.Ready, session.Phase);
        return session;
    }

    [Theory]
    [MemberData(nameof(Sets))]
    public async Task ALaunchTakesTheSetsReplicaThroughTheClientShowingPeopleAsTheActiveProfile(string set)
    {
        var server = Kit.Server(set);
        var store = Kit.SignedInStore();
        var session = Kit.Session(new Network().Serve(Kit.Https, server), store);
        await session.LaunchAsync(Kit.Cancel);
        var sync = session.Sync!;
        await sync.Started;

        Assert.False(sync.Replica.IsEmpty);
        Assert.Equal(Kit.Replicas(store), sync.Replica.Folder);
        Assert.Single(server.Sent("GET", "/sync/snapshot"));
        Assert.Equal(Kit.ActiveId(set), sync.Replica.Viewer);

        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Name == "Kit"));
        Assert.Same(sync, session.SignedIn!.Sync);
        Assert.Equal(Kit.KidId(set), sync.Replica.Viewer);
    }

    [Fact]
    public async Task TheNextLaunchKeepsTheReplica()
    {
        var server = Kit.Server();
        var store = Kit.SignedInStore();
        await BrowsingAsync(server, store);

        var again = Kit.Session(new Network().Serve(Kit.Https, server), store);
        await again.LaunchAsync(Kit.Cancel);
        await again.Sync!.Started;

        Assert.False(again.Sync.Replica.IsEmpty);
        Assert.Single(server.Sent("GET", "/sync/snapshot"));
    }

    [Fact]
    public async Task TheReplicaFollowsTheServerOnlyWhileAProfileBrowsesInTheForeground()
    {
        var server = Kit.Server();
        var session = Kit.Session(new Network().Serve(Kit.Https, server), Kit.SignedInStore());
        await session.LaunchAsync(Kit.Cancel);
        await session.Sync!.Started;
        Assert.Empty(server.Sent("GET", "/sync/version"));

        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Name == "Kit"));
        await Kit.Until(() => server.Sent("GET", "/sync/version").Count == 1);
        session.SetForeground(false);
        session.SetForeground(true);
        await Kit.Until(() => server.Sent("GET", "/sync/version").Count == 2);
    }

    [Fact]
    public async Task SigningOutSendsWhatIsUnsentThenDeletesTheReplica()
    {
        var server = Kit.Server();
        var store = Kit.SignedInStore();
        var session = await BrowsingAsync(server, store, new ManualTime());
        await session.SignedIn!.Sync.Queue.PutWatchStateAsync(true, Guid.CreateVersion7(), Kit.KidId());

        await session.SignOutAsync();

        var sent = Assert.Single(server.Sent("POST", "/sync/actions"));
        Assert.Equal("putWatchState", sent.Json.GetProperty("actions")[0].GetProperty("operationId").GetString());
        Assert.True(server.Requests.IndexOf(sent) < server.Requests.IndexOf(server.Sent("POST", "/auth/sign-out")[0]));
        Assert.False(Directory.Exists(Kit.Replicas(store)));
    }

    [Fact]
    public async Task ResetDropsWhatIsUnsentWithTheReplica()
    {
        var server = Kit.Server();
        var store = Kit.SignedInStore();
        var session = await BrowsingAsync(server, store, new ManualTime());
        // The follow loop's first catch-up sends the queue; once it polls, nothing sends until a ring.
        await Kit.Until(() => server.Sent("GET", "/sync/version").Count == 1);
        await session.SignedIn!.Sync.Queue.PutWatchStateAsync(true, Guid.CreateVersion7(), Kit.KidId());

        await session.ResetAsync();
        await Kit.Until(() => !Directory.Exists(Kit.Replicas(store)));

        Assert.Empty(server.Sent("POST", "/sync/actions"));
    }

    [Fact]
    public async Task AResetDropsWhatIsUnsentThoughAPassIsInFlight()
    {
        var server = Kit.Server();
        var store = Kit.SignedInStore();
        var session = await BrowsingAsync(server, store, new ManualTime());
        await Kit.Until(() => server.Sent("GET", "/sync/version").Count == 1);
        var sync = session.SignedIn!.Sync;
        var asked = new TaskCompletionSource();
        var page = new TaskCompletionSource<HttpResponseMessage>();
        server.OnAsync("GET", "/sync/changes", _ =>
        {
            asked.TrySetResult();
            return page.Task;
        });
        // Held, so the connection the pass sends through stays open until the pass has ended.
        var signedOut = new TaskCompletionSource<HttpResponseMessage>();
        server.OnAsync("POST", "/auth/sign-out", _ => signedOut.Task);
        var pass = sync.Engine.CatchUpAsync();
        await asked.Task;
        await sync.Queue.PutWatchStateAsync(true, Guid.CreateVersion7(), Kit.KidId());

        var reset = session.ResetAsync();
        // The page meets the action, which a pass going on would flush.
        page.SetResult(FakeServer.Answer(200, SyncKit.Page(1000)));
        await Task.WhenAny(pass);
        signedOut.SetResult(FakeServer.Answer(204));
        await reset;
        await Kit.Until(() => !Directory.Exists(Kit.Replicas(store)));

        Assert.Empty(server.Sent("POST", "/sync/actions"));
    }

    [Fact]
    public async Task ASignInStartsFromNoReplica()
    {
        var server = Kit.Server().Json("POST", "/auth/sign-in", Kit.SignInResult(Kit.Me()), 201);
        var store = new MemoryStore();
        Directory.CreateDirectory(Kit.Replicas(store));
        foreach (var file in Directory.EnumerateFiles(SyncKit.Seeded())) File.Copy(file, Path.Combine(Kit.Replicas(store), Path.GetFileName(file)));
        var session = Kit.Session(new Network().Serve(Kit.Https, server), store);
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = "media.example.com";
        await session.Server.CheckAsync();
        session.SignIn!.Email = "admin@example.test";
        session.SignIn.Password = "correct horse";

        await session.SignIn.SignInCommand.ExecuteAsync(null);
        await session.Sync!.Started;

        Assert.Single(server.Sent("GET", "/sync/snapshot"));
    }

    [Fact]
    public async Task MovingToAnotherHouseholdTakesItsReplica()
    {
        var visiting = Guid.CreateVersion7();
        var server = Kit.Server().Json("POST", "/auth/sign-in",
            Kit.SignInResult(Kit.Me(), households: $$"""[{"id":"{{Guid.CreateVersion7()}}","name":"Home"},{"id":"{{visiting}}","name":"The Riveras"}]"""), 201)
            .On("PUT", "/me/household", _ => FakeServer.Answer(204));
        var session = Kit.Session(new Network().Serve(Kit.Https, server));
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = "media.example.com";
        await session.Server.CheckAsync();
        session.SignIn!.Email = "admin@example.test";
        session.SignIn.Password = "correct horse";
        await session.SignIn.SignInCommand.ExecuteAsync(null);
        await session.Sync!.Started;

        await session.Household!.ChooseCommand.ExecuteAsync(session.Household.Households[1]);

        await Kit.Until(() => server.Sent("GET", "/sync/snapshot").Count == 2);
        Assert.True(server.Requests.IndexOf(server.Sent("GET", "/sync/snapshot")[1]) > server.Requests.IndexOf(server.Sent("PUT", "/me/household")[0]));
    }
}
