using System.Text.Json.Nodes;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Tests.Session;

public class OfflineTests
{
    private static readonly Guid Admin = Kit.ActiveId();

    /// <summary>A launch at the set's server that ends with Kit browsing, as a first launch leaves a device.</summary>
    private static async Task<AppSession> BrowsingAsync(FakeServer server, IAppStore store, ClientInfo? client = null)
    {
        var session = Kit.Session(new Network().Serve(Kit.Https, server), store, client);
        await session.LaunchAsync(Kit.Cancel);
        await session.Sync!.Started;
        if (session.Phase == Phase.Who) await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Name == "Kit"));
        foreach (var digit in "1234")
            if (session.Who?.PinProfile is not null) await session.Who.TypeDigitCommand.ExecuteAsync(digit.ToString());
        Assert.Equal(Phase.Ready, session.Phase);
        return session;
    }

    private static async Task<AppSession> LaunchedAsync(Network network, IAppStore store, ClientInfo? client = null)
    {
        var session = Kit.Session(network, store, client);
        await session.LaunchAsync(Kit.Cancel);
        return session;
    }

    private static string KitWithPin(string set = "current") => Kit.Me(set, me =>
        me["profiles"]!.AsArray().First(p => p!["name"]!.GetValue<string>() == "Kit")!["hasPin"] = true);

    [Fact]
    public async Task ALaunchTheServerDoesNotAnswerOpensOnTheMeTheLastOneKept()
    {
        var store = Kit.SignedInStore();
        await BrowsingAsync(Kit.Server(), store);

        var session = await LaunchedAsync(new Network(), store);

        Assert.Equal(Phase.Ready, session.Phase);
        Assert.Equal("Kit", session.SignedIn!.Profile.Name);
        Assert.False(session.SignedIn.Server.Reached);
    }

    [Fact]
    public async Task StationHoursAreInTheZoneTheServerLastNamedOfflineTooAndTheDevicesWhenItNamesNone()
    {
        var store = Kit.SignedInStore();
        var health = Contract.Read("current", "getHealth.json");
        await BrowsingAsync(Kit.Server().Json("GET", "/health", health.Replace("\"UTC\"", "\"America/Chicago\"")), store);

        var offline = await LaunchedAsync(new Network(), store);
        Assert.Equal("America/Chicago", offline.SignedIn!.ServerZone.Id);

        var online = await LaunchedAsync(new Network().Serve(Kit.Https, Kit.Server().Json("GET", "/health", health.Replace(",\"timeZone\":\"UTC\"", ""))), store);
        await Kit.Until(() => online.SignedIn!.ServerZone.Id == TimeZoneInfo.Local.Id);
    }

    [Fact]
    public async Task ALaunchOnTheKeptMeGoesBackToWhosWatchingWhenTheServerNoLongerHasTheProfile()
    {
        var store = Kit.SignedInStore();
        await BrowsingAsync(Kit.Server(), store);
        var without = Kit.Server().Json("GET", "/me", Kit.Me(change: me =>
        {
            var profiles = me["profiles"]!.AsArray();
            profiles.Remove(profiles.First(p => p!["name"]!.GetValue<string>() == "Kit"));
        }));

        var session = await LaunchedAsync(new Network().Serve(Kit.Https, without), store);

        Assert.Equal(Phase.Who, session.Phase);
        Assert.DoesNotContain(session.Who!.Profiles, p => p.Name == "Kit");
    }

    [Fact]
    public async Task OfflineAProfileTheReplicaSaysHasNoPinIsSwitchedToAndTheServerToldOnceItAnswers()
    {
        var server = Kit.Server();
        var store = Kit.SignedInStore();
        await BrowsingAsync(server, store, Kit.Xbox);
        var network = new Network();
        var session = await LaunchedAsync(network, store, Kit.Xbox);
        Assert.Equal(Phase.Who, session.Phase);

        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Id == Admin));
        Assert.Equal(Phase.Ready, session.Phase);
        Assert.Empty(server.Sent("POST", $"/profiles/{Admin}/unlock"));

        network.Serve(Kit.Https, server);
        await session.SignedIn!.Api.Me.GetAsync(cancellationToken: Kit.Cancel);

        await Kit.Until(() => server.Sent("POST", $"/profiles/{Admin}/unlock").Count == 1);
        Assert.Equal(Phase.Ready, session.Phase);
    }

    [Fact]
    public async Task OfflineAProfileTheReplicaSaysHasAPinCannotBeSwitchedTo()
    {
        var store = Kit.SignedInStore();
        await BrowsingAsync(Kit.Server(), store, Kit.Xbox);
        var session = await LaunchedAsync(new Network(), store, Kit.Xbox);
        await session.Sync!.Replica.WriteAsync(db => (db.Execute("UPDATE account SET has_pin = 1 WHERE id = ?1", Sql.Bytes(Admin)), ReplicaChanges.None));

        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Id == Admin));

        Assert.Equal(Phase.Who, session.Phase);
        Assert.Equal("Can’t reach that server.", session.Who.Error);
    }

    [Fact]
    public async Task ALockTheServerNeverHeardIsKeptSoTheNextLaunchAsksForThePin()
    {
        var store = Kit.SignedInStore();
        await BrowsingAsync(Kit.Server().Json("GET", "/me", KitWithPin()), store);
        var offline = await LaunchedAsync(new Network(), store);
        Assert.Equal(Phase.Ready, offline.Phase);

        offline.SwitchProfile();
        var next = await LaunchedAsync(new Network(), store);

        Assert.Equal(Phase.Who, next.Phase);
        Assert.Equal("Kit", next.Who!.PinProfile?.Name);
    }

    [Fact]
    public async Task ALaunchWhoseLibraryNeedsAnUpdateWaitsForTheServerEvenWithAMeKept()
    {
        var server = Kit.Server();
        var store = Kit.SignedInStore();
        await BrowsingAsync(server, store);
        var folder = Kit.Replicas(store);
        using (var db = Sql.Connect(Path.Combine(folder, File.ReadAllText(Path.Combine(folder, "current")).Trim())))
        {
            ReplicaPeople.Register(db, () => null);
            db.Execute("ALTER TABLE chapter DROP COLUMN title");
        }
        var network = new Network();

        var held = await LaunchedAsync(network, store);
        Assert.Equal(Phase.Unreachable, held.Phase);
        Assert.True(held.LibraryHeld);

        network.Serve(Kit.Https, server);
        await held.LaunchCommand.ExecuteAsync(null);

        Assert.Equal(Phase.Ready, held.Phase);
        Assert.False(held.LibraryHeld);
        Assert.False(held.Sync!.Replica.IsEmpty);
        Assert.Equal(2, server.Sent("GET", "/sync/snapshot").Count);
    }

    [Fact]
    public async Task ChangesLostWithADamagedQueueAreSaidOnceAProfileBrowses()
    {
        var store = Kit.SignedInStore();
        var folder = Kit.Replicas(store);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, Replica.QueueName), Enumerable.Repeat((byte)0x42, 4096).ToArray());
        var session = Kit.Session(new Network().Serve(Kit.Https, Kit.Server()), store, Kit.Xbox);
        List<string> said = [];
        session.Said += said.Add;

        await session.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Who, session.Phase);
        Assert.Empty(said);

        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Name == "Kit"));
        Assert.Equal(["Some changes made offline were lost."], said);
    }
}
