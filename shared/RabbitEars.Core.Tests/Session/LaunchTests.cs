using System.Text.Json.Nodes;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Session;

public class LaunchTests
{
    public static TheoryData<string> Sets => [.. Contract.Sets];

    [Theory]
    [MemberData(nameof(Sets))]
    public async Task ALaunchReadsEverySetIntoWhosWatchingAndBrowsesAsTheProfilePicked(string set)
    {
        var server = Kit.Server(set);
        var session = Kit.Session(new Network().Serve(Kit.Https, server), Kit.SignedInStore());
        await session.LaunchAsync(Kit.Cancel);

        Assert.Equal(Phase.Who, session.Phase);
        var who = session.Who!;
        Assert.Equal(set == "future" ? 3 : 2, who.Profiles.Count);
        Assert.Equal("This device is in admin@example.test.", who.HouseholdLine);
        await who.ChooseCommand.ExecuteAsync(who.Profiles.First(p => p.Name == "Kit"));

        Assert.Equal(Phase.Ready, session.Phase);
        Assert.Equal(Kit.KidId(set), session.SignedIn!.ProfileId);
        Assert.Equal("Bearer device-token", Assert.Single(server.Sent("POST", "/profiles/{id}/unlock")).Authorization()!.ToString());
        Assert.Single(server.Sent("POST", "/me/lock"));
        Assert.Equal("Test", session.ServerName);
    }

    [Fact]
    public async Task TheDesktopResumesTheLastProfileAndTheXboxAsksWhosWatching()
    {
        var store = Kit.SignedInStore();
        var first = Kit.Session(new Network().Serve(Kit.Https, Kit.Server()), store);
        await first.LaunchAsync(Kit.Cancel);
        await first.Who!.ChooseCommand.ExecuteAsync(first.Who.Profiles.First(p => p.Name == "Kit"));

        var desktop = Kit.Session(new Network().Serve(Kit.Https, Kit.Server()), store);
        await desktop.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Ready, desktop.Phase);
        Assert.Equal(Kit.KidId(), desktop.SignedIn!.ProfileId);

        var xboxStore = Kit.SignedInStore();
        var xbox = Kit.Session(new Network().Serve(Kit.Https, Kit.Server()), xboxStore, Kit.Xbox);
        await xbox.LaunchAsync(Kit.Cancel);
        await xbox.Who!.ChooseCommand.ExecuteAsync(xbox.Who.Profiles.First(p => p.Name == "Kit"));
        var again = Kit.Session(new Network().Serve(Kit.Https, Kit.Server()), xboxStore, Kit.Xbox);
        await again.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Who, again.Phase);
    }

    [Fact]
    public async Task ARememberedProfileWithAPinOpensWhosWatchingOnItsPinUnlessSkipped()
    {
        var store = Kit.SignedInStore();
        var server = Kit.Server().Json("GET", "/me", Kit.Me(change: KidHasPin));
        var first = Kit.Session(new Network().Serve(Kit.Https, server), store);
        await first.LaunchAsync(Kit.Cancel);
        first.Memory = first.Memory with { LastProfileId = Kit.KidId(), SkipPin = false };

        var again = Kit.Session(new Network().Serve(Kit.Https, server), store);
        await again.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Who, again.Phase);
        Assert.Equal("Enter Kit’s PIN", again.Who!.PinTitle);
    }

    [Fact]
    public async Task ARevokedTokenAsksToSignInAtTheSameServer()
    {
        var store = Kit.SignedInStore();
        var server = Kit.Server().On("GET", "/me", _ => FakeServer.Refusal(401, "unauthorized"));
        var session = Kit.Session(new Network().Serve(Kit.Https, server), store);
        await session.LaunchAsync(Kit.Cancel);

        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.Null(store.GetSecret("token"));
        Assert.Equal("https://media.example.com/", store.Get("server"));
        Assert.Equal("media.example.com", session.SignIn!.ServerAddress);
    }

    [Fact]
    public async Task AProxysUnauthorizedIsNoSignOut()
    {
        var store = Kit.SignedInStore();
        var server = Kit.Server().On("GET", "/me", _ => FakeServer.Answer(401, "<html></html>")).On("GET", "/health", _ => FakeServer.Answer(502));
        var session = Kit.Session(new Network().Serve(Kit.Https, server), store);
        await session.LaunchAsync(Kit.Cancel);

        Assert.Equal(Phase.Unreachable, session.Phase);
        Assert.Equal("device-token", store.GetSecret("token"));
    }

    [Fact]
    public async Task AServerRefusingThisBuildShowsTheAppNeedsAnUpdate()
    {
        var store = Kit.SignedInStore();
        var server = Kit.Server().On("GET", "/me", _ => Kit.TooOld());
        var session = Kit.Session(new Network().Serve(Kit.Https, server), store);
        await session.LaunchAsync(Kit.Cancel);

        Assert.Equal(Phase.Mismatched, session.Phase);
        Assert.Equal("This app needs an update", session.Mismatch!.Title);
        Assert.Equal("device-token", store.GetSecret("token"));
    }

    [Theory]
    [InlineData("0.59.2", "This server needs an update", "media.example.com runs Rabbit Ears 0.59.2. This app needs 0.60.0 or later.")]
    [InlineData("0.70.0", "This app and the server don’t match", "media.example.com runs Rabbit Ears 0.70.0; this app was built for 0.63.0. Update whichever is older.")]
    public async Task AnAnswerThatDoesNotReadNamesTheVersionHealthGives(string version, string title, string detail)
    {
        var server = Kit.Server().Json("GET", "/me", "[1,2]").Json("GET", "/health", Kit.Health(version));
        var session = Kit.Session(new Network().Serve(Kit.Https, server), Kit.SignedInStore());
        await session.LaunchAsync(Kit.Cancel);

        Assert.Equal(Phase.Mismatched, session.Phase);
        Assert.Equal(new VersionMismatch(title, detail), session.Mismatch);
    }

    [Fact]
    public async Task TheLaunchAndAnUnreachableServerShowItsAddressAndWhetherItIsEncrypted()
    {
        var store = Kit.SignedInStore();
        var fresh = Kit.Session(new Network(), new MemoryStore());
        Assert.Equal(("", "", true), (fresh.ServerAddress, fresh.LaunchServer, fresh.ServerEncrypted));

        var session = Kit.Session(new Network(), store);
        await session.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Unreachable, session.Phase);
        Assert.Equal(("media.example.com", "media.example.com", true), (session.ServerAddress, session.LaunchServer, session.ServerEncrypted));
        store.Set("server-name", "Den");
        await session.LaunchAsync(Kit.Cancel);
        Assert.Equal("Den", session.LaunchServer);

        var plain = Kit.Session(new Network(), Kit.SignedInStore("http://192.168.1.5:8477/"));
        Assert.Equal(("192.168.1.5 (not encrypted)", false), (plain.ServerAddressLine, plain.ServerEncrypted));
        Assert.Equal("media.example.com", session.ServerAddressLine);
    }

    [Fact]
    public async Task AServerThatDoesNotAnswerKeepsTheSessionForRetry()
    {
        var store = Kit.SignedInStore();
        var network = new Network();
        var session = Kit.Session(network, store);
        await session.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Unreachable, session.Phase);
        Assert.Equal("device-token", store.GetSecret("token"));

        network.Serve(Kit.Https, Kit.Server());
        await session.LaunchCommand.ExecuteAsync(null);
        Assert.Equal(Phase.Who, session.Phase);
    }

    [Fact]
    public async Task AStoredPlainHttpServerIsUsedOnlyWhenThePersonAgreedToIt()
    {
        var network = new Network().Serve("http://192.168.1.5:8477", Kit.Server().Json("GET", "/me", Kit.Me(change: me => me.Remove("serverKey"))));
        var store = Kit.SignedInStore("http://192.168.1.5:8477/");
        var refused = Kit.Session(network, store);
        await refused.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Server, refused.Phase);
        Assert.Empty(network.Asked);

        store.Set("plain-http-servers", "http://192.168.1.5:8477/");
        var agreed = Kit.Session(network, store);
        await agreed.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Who, agreed.Phase);
    }

    [Fact]
    public async Task APlainHttpSessionMovesToTlsWithTheKeyMeNames()
    {
        var server = Kit.Server();
        var network = new Network().Serve("http://192.168.1.5:8477", server).Serve("https://192.168.1.5:8477", server);
        var store = Kit.SignedInStore("http://192.168.1.5:8477/");
        store.Set("plain-http-servers", "http://192.168.1.5:8477/");
        var session = Kit.Session(network, store);
        await session.LaunchAsync(Kit.Cancel);

        Assert.Equal(Phase.Who, session.Phase);
        Assert.Equal("https://192.168.1.5:8477/", store.Get("server"));
        Assert.Equal("c28794b89695225f78e05e354bf829e5b53296653f9ad329ea8771c63629ee6e", store.Get("server-pin"));
        Assert.Empty(store.Get("plain-http-servers")!);
        Assert.Equal("https", Assert.Single(server.Sent("POST", "/me/lock")).Request.RequestUri!.Scheme);
    }

    [Fact]
    public async Task APlainHttpSessionBrowsingMovesToTlsAtOnceWhenMeFirstNamesTheKey()
    {
        var server = Kit.Server().Json("GET", "/me", Kit.Me(change: me => me.Remove("serverKey")));
        var network = new Network().Serve("http://192.168.1.5:8477", server).Serve("https://192.168.1.5:8477", server);
        var store = Kit.SignedInStore("http://192.168.1.5:8477/");
        store.Set("plain-http-servers", "http://192.168.1.5:8477/");
        var session = Kit.Session(network, store);
        await session.LaunchAsync(Kit.Cancel);
        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles[0]);
        var signedIn = session.SignedIn!;
        Assert.False(signedIn.Server.Endpoint.Encrypted);

        server.Json("GET", "/me", Kit.Me());
        var events = 0;
        server.OnAsync("GET", "/events", async s =>
        {
            if (Interlocked.Increment(ref events) == 1) return FakeServer.Answer(200, """{"cursor":"c1","resync":false,"events":[{"kind":"household"}]}""");
            await Task.Delay(Timeout.Infinite, Kit.Cancel);
            return FakeServer.Answer(200);
        });
        session.SetForeground(false);
        session.SetForeground(true);
        await Kit.Until(() => store.Get("server") == "https://192.168.1.5:8477/");

        Assert.Equal(Phase.Ready, session.Phase);
        Assert.Same(signedIn, session.SignedIn);
        Assert.Equal(new Uri("https://192.168.1.5:8477/"), signedIn.Server.Endpoint.BaseUri);
        Assert.NotNull(session.Known(signedIn.Server.Endpoint));
        var before = server.Requests.Count;
        await signedIn.Api.Me.GetAsync(cancellationToken: Kit.Cancel);
        Assert.All(server.Requests.Skip(before), r => Assert.Equal("https", r.Request.RequestUri!.Scheme));
        Assert.Empty(store.Get("plain-http-servers")!);
    }

    private static void KidHasPin(JsonObject me)
    {
        foreach (var p in me["profiles"]!.AsArray())
            if ((string?)p!["name"] == "Kit") p["hasPin"] = true;
    }
}

public class SignedInSessionTests
{
    private static async Task<(AppSession Session, FakeServer Server, MemoryStore Store)> Browsing(TimeProvider? time = null)
    {
        var server = Kit.Server();
        var store = Kit.SignedInStore();
        var session = Kit.Session(new Network().Serve(Kit.Https, server), store, time: time);
        await session.LaunchAsync(Kit.Cancel);
        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles[0]);
        Assert.Equal(Phase.Ready, session.Phase);
        return (session, server, store);
    }

    [Fact]
    public async Task TheServerSigningTheDeviceOutAsksToSignInAndForgetsTheToken()
    {
        var (session, server, store) = await Browsing();
        server.On("GET", "/me", _ => FakeServer.Refusal(401, "unauthorized"));
        await Assert.ThrowsAsync<ApiFailure>(() => session.SignedIn!.Api.Me.GetAsync(cancellationToken: Kit.Cancel));

        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.Null(session.SignedIn);
        Assert.Null(store.GetSecret("token"));
        Assert.Equal("https://media.example.com/", store.Get("server"));
    }

    [Fact]
    public async Task ALockElsewhereReturnsToWhosWatchingAndTooOldShowsTheMismatch()
    {
        var (session, server, _) = await Browsing();
        server.On("GET", "/me", _ => FakeServer.Refusal(403, "device_locked"));
        await Assert.ThrowsAsync<ApiFailure>(() => session.SignedIn!.Api.Me.GetAsync(cancellationToken: Kit.Cancel));
        Assert.Equal(Phase.Who, session.Phase);

        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles[0]);
        server.On("GET", "/me", _ => Kit.TooOld());
        await Assert.ThrowsAsync<ApiFailure>(() => session.SignedIn!.Api.Me.GetAsync(cancellationToken: Kit.Cancel));
        Assert.Equal(Phase.Mismatched, session.Phase);
        Assert.Equal("This app needs an update", session.Mismatch!.Title);
    }

    [Fact]
    public async Task SigningOutTellsTheServerForgetsTheTokenAndKeepsTheServer()
    {
        var (session, server, store) = await Browsing();
        await session.SignOutCommand.ExecuteAsync(null);

        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.Null(store.GetSecret("token"));
        Assert.Equal("https://media.example.com/", store.Get("server"));
        Assert.Equal("Bearer device-token", Assert.Single(server.Sent("POST", "/auth/sign-out")).Authorization()!.ToString());
    }

    [Fact]
    public async Task LiveUpdatesRunOnlyWhileBrowsingInTheForeground()
    {
        var (session, server, _) = await Browsing();
        var live = session.SignedIn!.Live;
        Assert.True(live.Running);
        session.SetForeground(false);
        Assert.False(live.Running);
        session.SetForeground(true);
        Assert.True(live.Running);

        session.SwitchProfileCommand.Execute(null);
        Assert.Equal(Phase.Who, session.Phase);
        Assert.False(live.Running);
        await Kit.Until(() => server.Sent("POST", "/me/lock").Count == 2);
    }

    [Fact]
    public async Task AHouseholdEventReadsMeAgainAndLeavesForWhosWatchingOnceTheProfileIsLocked()
    {
        var (session, server, _) = await Browsing();
        var changed = 0;
        session.SignedIn!.MeChanged += () => changed++;
        var events = 0;
        server.OnAsync("GET", "/events", async s =>
        {
            if (Interlocked.Increment(ref events) == 1) return FakeServer.Answer(200, """{"cursor":"c1","resync":false,"events":[{"kind":"household"}]}""");
            // Held, as a poll with nothing to tell.
            await Task.Delay(Timeout.Infinite, Kit.Cancel);
            return FakeServer.Answer(200);
        });
        session.SetForeground(false);
        session.SetForeground(true);
        await Kit.Until(() => changed == 1);
        Assert.Equal(Phase.Ready, session.Phase);

        server.Json("GET", "/me", Kit.Me(change: me => me["locked"] = true));
        events = 0;
        session.SetForeground(false);
        session.SetForeground(true);
        await Kit.Until(() => session.Phase == Phase.Who);
    }

    [Fact]
    public async Task ErrorsReportedWhileBrowsingAreSent()
    {
        var (session, server, _) = await Browsing();
        server.On("POST", "/client-errors", _ => FakeServer.Answer(204));
        session.SignedIn!.Reporter.Report("home", "A field did not read.");
        await Kit.Until(() => server.Sent("POST", "/client-errors").Count == 1);
        var entry = server.Sent("POST", "/client-errors")[0].Json.GetProperty("entries")[0];
        Assert.Equal("home", entry.GetProperty("context").GetString());
    }
}
