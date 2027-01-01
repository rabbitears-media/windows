using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using RabbitEars.Core.Tests.Sync;

namespace RabbitEars.Core.Tests.Settings;

/// <summary>
/// Troubleshooting's clears: Clear cached data, the replica and its unsent changes loaded again; and
/// Reset, everything this device keeps, then signed out to its first run.
/// </summary>
public class ResetTests
{
    [Fact]
    public async Task AResetForgetsEverythingThisDeviceKeepsAndSignsOutToTheServerPage()
    {
        var (session, server, _) = await SettingsTests.Settings();
        server.On("POST", "/client-errors", _ => FakeServer.Answer(204));
        session.Reporter.Report("home", "Failure");
        var store = session.Store;
        store.Set("window", "800x600");
        Assert.NotNull(store.Get("server-id"));
        Assert.NotNull(store.Get("server-version"));
        var troubleshooting = (TroubleshootingViewModel)Screens.Create(new TroubleshootingRoute(), session);
        await troubleshooting.AppearAsync();
        Assert.True(troubleshooting.OffersReset);
        Assert.Equal("Reset this PC?", troubleshooting.ResetQuestion);
        Assert.Equal("This removes everything Rabbit Ears keeps on this PC, preferences included, and signs out.", troubleshooting.ResetMessage);

        await troubleshooting.ResetCommand.ExecuteAsync(null);

        Assert.Equal(Phase.Server, session.Phase);
        Assert.Equal("", session.Server.Address);
        Assert.Equal(SessionText.ProductName, session.ServerName);
        Assert.Null(session.SignedIn);
        Assert.All(["server", "server-id", "server-key", "server-name", "server-version", "window"], key => Assert.Null(store.Get(key)));
        Assert.Null(store.GetSecret("token"));
        Assert.Empty(session.Reporter.Recent());
        Assert.Equal("Bearer device-token", Assert.Single(server.Sent("POST", "/auth/sign-out")).Authorization()!.ToString());

        await session.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Server, session.Phase);
        Assert.Equal("", session.Server.Address);
    }

    [Fact]
    public async Task AKidIsOfferedNoResetAndTheXboxAsksAboutItself()
    {
        var (kid, _, _) = await SettingsTests.Settings(kid: true);
        var kidPage = (TroubleshootingViewModel)Screens.Create(new TroubleshootingRoute(), kid);
        await kidPage.AppearAsync();
        Assert.False(kidPage.OffersReset);

        var (xbox, _, _) = await SettingsTests.Settings(client: Kit.Xbox);
        var xboxPage = (TroubleshootingViewModel)Screens.Create(new TroubleshootingRoute(), xbox);
        await xboxPage.AppearAsync();
        Assert.True(xboxPage.OffersReset);
        Assert.Equal("Reset this Xbox?", xboxPage.ResetQuestion);
        Assert.Equal("This removes everything Rabbit Ears keeps on this Xbox, preferences included, and signs out.", xboxPage.ResetMessage);
    }

    [Fact]
    public async Task ClearCachedDataDropsTheLibraryAndUnsentChangesThenBrowsesAgainOnAFreshSnapshot()
    {
        var (session, server, _) = await SettingsTests.Settings();
        await session.Sync!.Started;
        server.On("POST", "/sync/actions", _ => FakeServer.Refusal(500, "internal"));
        var before = session.SignedIn!;
        await session.Sync.Queue.PutWatchStateAsync(true, SyncKit.Started, before.ProfileId);
        var page = (TroubleshootingViewModel)Screens.Create(new TroubleshootingRoute(), session);
        await page.AppearAsync();
        Assert.Equal("1", page.Rows.Single(r => r.Label == "Offline changes").Value);
        Assert.True(page.CanClear);
        Assert.Matches(@"^Library \d+(\.\d+)? (KB|MB) · Artwork \d+ bytes$", page.ClearDetail);
        Assert.Equal(("Clear cached data", "Clear cached data?"), (TroubleshootingViewModel.ClearTitle, TroubleshootingViewModel.ClearQuestion));
        const string lost = " 1 change made here hasn’t reached your server and will be lost.";
        Assert.Equal(
            "This removes the library and artwork kept on this PC and loads them again from your server, which can take a few minutes. " +
            "You stay signed in, and your preferences stay." + lost, page.ClearMessage);
        Assert.Equal("This removes everything Rabbit Ears keeps on this PC, preferences included, and signs out." + lost, page.ResetMessage);
        var snapshots = server.Sent("GET", "/sync/snapshot").Count;

        await page.ClearCommand.ExecuteAsync(null);

        Assert.Equal(Phase.Ready, session.Phase);
        Assert.NotSame(before, session.SignedIn);
        Assert.Equal(before.ProfileId, session.SignedIn!.ProfileId);
        Assert.Equal(snapshots + 1, server.Sent("GET", "/sync/snapshot").Count);
        Assert.False(session.Sync!.Replica.IsEmpty);
        Assert.Empty(SyncKit.Queued(session.ReplicaFolder));
        Assert.NotNull(session.Store.GetSecret("token"));

        var offline = Kit.Session(new Network(), session.Store);
        await offline.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Ready, offline.Phase);
        Assert.Equal(before.ProfileId, offline.SignedIn!.ProfileId);
    }

    [Fact]
    public async Task OfflineOnlyResetCanClear()
    {
        var (online, _, _) = await SettingsTests.Settings();
        await online.Sync!.Started;
        var session = Kit.Session(new Network(), online.Store);
        await session.LaunchAsync(Kit.Cancel);
        await Kit.Until(() => session.SignedIn?.Server.Reached == false);
        var page = (TroubleshootingViewModel)Screens.Create(new TroubleshootingRoute(), session);
        await page.AppearAsync();

        Assert.False(page.CanClear);
        Assert.Equal("Needs a connection to your server", page.ClearDetail);
        Assert.True(page.OffersReset);
        Assert.Equal("This removes everything Rabbit Ears keeps on this PC, preferences included, and signs out.", page.ResetMessage);
    }
}
