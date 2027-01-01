using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Tests.Session;

namespace RabbitEars.Core.Tests.Settings;

/// <summary>Troubleshooting's Reset: everything this device keeps, then signed out to its first run.</summary>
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
}
