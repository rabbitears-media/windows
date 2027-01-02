using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;

namespace RabbitEars.Core.Tests.Session;

/// <summary>A server on the local network found again at a new address, proved by its id before the token goes there.</summary>
public class RediscoveryTests
{
    private const string Old = "https://192.168.1.5:8477";
    private const string Pin = "b2b861aadd582baf747bacf4c4848bbfc2bfc918188a1f79406a1b5adff1b40d";
    private const string ServerId = "01a2d45c-7118-7181-8c49-42c7ad658146";

    private sealed class Found(params string[] addresses) : IServerDiscovery
    {
        public int Browses { get; private set; }

        public async IAsyncEnumerable<FoundServer> BrowseAsync([EnumeratorCancellation] CancellationToken cancel)
        {
            Browses++;
            foreach (var address in addresses)
            {
                await Task.Yield();
                yield return new FoundServer("Media", address);
            }
        }
    }

    private static MemoryStore Store(string? serverId = ServerId)
    {
        var store = Kit.SignedInStore(Old + "/", Pin);
        store.Set("server-id", serverId);
        return store;
    }

    /// <summary>A server that answers Health with another server's id.</summary>
    private static FakeServer Impostor() =>
        Kit.Server().Json("GET", "/health", """{"status":"ok","version":"0.65.0","serverName":"Media","serverId":"01a2cbfa-0000-7000-8000-00000000beef"}""");

    /// <summary>A captive portal, which answers whatever is asked with its own page.</summary>
    private static FakeServer Portal()
    {
        static HttpResponseMessage Page(Sent _) => new(HttpStatusCode.OK) { Content = new StringContent("<html>Sign in to the Wi-Fi</html>", Encoding.UTF8, "text/html") };
        return new FakeServer().On("GET", "/me", Page).On("POST", "/me/lock", Page).On("GET", "/health", Page);
    }

    /// <summary>A session signed in at Old, launched, with the server then answering at Moved and what is given at Old.</summary>
    /// <summary>Launches, then waits for the sync's first catch-up, the one request still out, so no later change of network meets it.</summary>
    private static async Task LaunchAsync(AppSession session)
    {
        await session.LaunchAsync(Kit.Cancel);
        if (session.Sync is { } sync) await sync.Started;
    }

    private static async Task<(AppSession Session, MemoryStore Store, Found Discovery)> MovedAsync(Network network, FakeServer server, FakeServer? atOld)
    {
        var store = Store();
        var discovery = new Found("192.168.1.9:8477");
        var session = Session(network.Serve(Old, server), store, discovery);
        await LaunchAsync(session);
        if (atOld is not null) network.Serve(Old, atOld).Serve(Moved, server);
        return (session, store, discovery);
    }

    private const string Moved = "https://192.168.1.9:8477";

    private static AppSession Session(Network network, MemoryStore store, IServerDiscovery discovery, TimeProvider? time = null) =>
        new(Kit.Windows, store, Kit.Replicas(store), network, time) { Discovery = discovery, Probe = (_, _, _) => Task.FromException<string>(new IOException("No handshake.")) };

    /// <summary>A store signed in at the server's public address, with what a launch keeps of its Me.</summary>
    private static MemoryStore PublicStore()
    {
        var store = Kit.SignedInStore();
        store.Set("server-id", ServerId);
        store.Set("server-key", Pin);
        return store;
    }

    private static Task<Api.Models.Me?> Me(AppSession session, CancellationToken? cancel = null) =>
        session.Connection!.Api.Me.GetAsync(cancellationToken: cancel ?? Kit.Cancel);

    [Fact]
    public async Task TheFirstServerFoundThatProvesItsIdIsReachedThereAndTheSignInKept()
    {
        var impostor = Impostor();
        var server = Kit.Server();
        var network = new Network().Serve("https://192.168.1.20:8477", impostor).Serve("https://192.168.1.9:8477", server);
        var store = Store();
        var session = Session(network, store, new Found("192.168.1.20:8477", "192.168.1.9:8477"));
        await LaunchAsync(session);

        Assert.Equal(Phase.Who, session.Phase);
        Assert.Equal(new Uri("https://192.168.1.9:8477/"), session.Connection!.Endpoint.BaseUri);
        Assert.Equal(Pin, session.Connection.Endpoint.Pin);
        Assert.Equal(Old + "/", store.Get("server"));
        Assert.Equal("https://192.168.1.9:8477/", store.Get("server-address"));
        Assert.Equal(["/health"], impostor.Requests.Select(r => r.Path));
        Assert.False(network.TokenSentTo("https://192.168.1.20:8477", impostor));
        Assert.Equal("/health", server.Requests[0].Path);
        Assert.Null(server.Requests[0].Authorization());
        Assert.NotNull(session.Known(session.Connection.Endpoint));
    }

    [Fact]
    public async Task TheNextLaunchGoesWhereTheServerWasLastFound()
    {
        var server = Kit.Server();
        var network = new Network().Serve("https://192.168.1.9:8477", server);
        var store = Store();
        store.Set("server-address", "https://192.168.1.9:8477/");
        var discovery = new Found();
        var session = Session(network, store, discovery);
        await LaunchAsync(session);

        Assert.Equal(Phase.Who, session.Phase);
        Assert.Equal(0, discovery.Browses);
        Assert.DoesNotContain(network.Asked, u => u.Host == "192.168.1.5");
    }

    [Fact]
    public async Task WhatThisDeviceKeepsForTheServerSurvivesItsMove()
    {
        var server = Kit.Server();
        var network = new Network().Serve("https://192.168.1.9:8477", server);
        var store = Store();
        store.Set($"profile-memory 192.168.1.5:8477 {Kit.ActiveId()}", $"1 1 {Kit.ActiveId()}");
        store.Set($"profile 192.168.1.5:8477 {Kit.ActiveId()} sort", "title");
        var session = Session(network, store, new Found("192.168.1.9:8477"));
        await LaunchAsync(session);

        Assert.Equal(Phase.Ready, session.Phase);
        Assert.Equal("title", new ProfileValues(session.SignedIn!).Get("sort"));
    }

    [Fact]
    public async Task NoCandidateIsAskedOverPlainHttpNorWithoutTheServersIdKnown()
    {
        var plain = Kit.Server();
        var network = new Network().Serve("http://192.168.1.9:8477", plain);
        var session = Session(network, Store(), new Found("192.168.1.9:8477"));
        await LaunchAsync(session);
        Assert.Equal(Phase.Unreachable, session.Phase);
        Assert.Empty(plain.Requests);

        var unknown = new Found("192.168.1.9:8477");
        var withoutId = Session(new Network().Serve("https://192.168.1.9:8477", Kit.Server()), Store(serverId: null), unknown);
        await LaunchAsync(withoutId);
        Assert.Equal(Phase.Unreachable, withoutId.Phase);
        Assert.Equal(0, unknown.Browses);
    }

    [Fact]
    public async Task ALaunchKeepsTheServersId()
    {
        var store = Store(serverId: null);
        var session = Session(new Network().Serve(Old, Kit.Server()), store, new Found());
        await LaunchAsync(session);

        Assert.Equal(Phase.Who, session.Phase);
        Assert.Equal(ServerId, store.Get("server-id"));
        Assert.Equal(Pin, store.Get("server-key"));
    }

    [Fact]
    public async Task AServerThatMovesWhileSignedInIsFollowedByItsIdAndTheRequestSentThere()
    {
        var server = Kit.Server();
        var impostor = Impostor();
        var network = new Network().Serve(Old, server).Serve("https://192.168.1.20:8477", impostor);
        var store = Store();
        var session = Session(network, store, new Found("192.168.1.20:8477", "192.168.1.9:8477"));
        await LaunchAsync(session);
        network.Drop(Old).Serve("https://192.168.1.9:8477", server);

        await session.Connection!.Api.Profiles[Kit.ActiveId()].Preferences.PutAsync(new Api.Models.ProfilePreferences { Autoplay = false }, cancellationToken: Kit.Cancel);

        Assert.Equal(new Uri("https://192.168.1.9:8477/"), session.Connection.Endpoint.BaseUri);
        Assert.Equal(Pin, session.Connection.Endpoint.Pin);
        Assert.Equal("https://192.168.1.9:8477/", store.Get("server-address"));
        var put = Assert.Single(server.Sent("PUT", "/profiles/{id}/preferences"));
        Assert.Equal("""{"autoplay":false}""", put.Json.GetRawText());
        Assert.Equal("https://192.168.1.9:8477", put.Request.RequestUri!.GetLeftPart(UriPartial.Authority));
        Assert.NotNull(put.Authorization());
        Assert.Equal(["/health"], impostor.Requests.Select(r => r.Path));
        Assert.False(network.TokenSentTo("https://192.168.1.20:8477", impostor));
    }

    [Fact]
    public async Task NothingIsLookedForInTheBackgroundNorForACallerThatGaveUp()
    {
        var discovery = new Found("192.168.1.9:8477");
        var network = new Network().Serve(Old, Kit.Server());
        var session = Session(network, Store(), discovery);
        await LaunchAsync(session);
        network.Drop(Old).Serve("https://192.168.1.9:8477", Kit.Server());

        session.SetForeground(false);
        await Assert.ThrowsAsync<HttpRequestException>(() => Me(session));
        Assert.Equal(0, discovery.Browses);

        session.SetForeground(true);
        network.Hold(Old);
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(Kit.Cancel);
        var asked = network.Asked.Count;
        var call = Me(session, giveUp.Token);
        await Kit.Until(() => network.Asked.Count > asked);
        await giveUp.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.Equal(0, discovery.Browses);
    }

    [Fact]
    public async Task ACallACaptivePortalAnsweredIsSentAgainWhereTheServerIsFound()
    {
        var server = Kit.Server();
        var portal = Portal();
        var (session, _, _) = await MovedAsync(new Network(), server, portal);

        Assert.NotNull(await Me(session));

        Assert.Equal(new Uri(Moved + "/"), session.Connection!.Endpoint.BaseUri);
        Assert.Equal(["/me", "/health"], portal.Requests.Select(r => r.Path));
        Assert.Equal(Moved, server.Sent("GET", "/me")[^1].Request.RequestUri!.GetLeftPart(UriPartial.Authority));
    }

    [Fact]
    public async Task APostSomethingElseAnsweredFailsAsUnansweredAndIsNotSentAgain()
    {
        var server = Kit.Server();
        var (session, _, _) = await MovedAsync(new Network(), server, Portal());
        var locks = server.Sent("POST", "/me/lock").Count;

        await Assert.ThrowsAsync<HttpRequestException>(() => session.Connection!.Api.Me.Lock.PostAsync(cancellationToken: Kit.Cancel));

        Assert.Equal(new Uri(Moved + "/"), session.Connection!.Endpoint.BaseUri);
        Assert.Equal(locks, server.Sent("POST", "/me/lock").Count);
    }

    [Fact]
    public async Task AnErrorAnswerWhereHealthProvesTheServerStands()
    {
        var server = Kit.Server();
        var (session, _, discovery) = await MovedAsync(new Network(), server, null);
        server.Json("GET", "/me", """{"code":"internal","message":"Broken."}""", 500);
        var healths = server.Sent("GET", "/health").Count;

        var failure = await Assert.ThrowsAsync<ApiFailure>(() => Me(session));

        Assert.Equal(500, failure.Status);
        Assert.Equal(healths + 1, server.Sent("GET", "/health").Count);
        Assert.Equal(0, discovery.Browses);
        Assert.Equal(new Uri(Old + "/"), session.Connection!.Endpoint.BaseUri);
    }

    [Fact]
    public async Task AnErrorAnswerWhereHealthDoesNotProveTheServerIsSentAgainWhereItIsFound()
    {
        var server = Kit.Server();
        var proxy = Impostor().Json("GET", "/me", Contract.Read("current", "getMe-401.json"), 401);
        var (session, store, _) = await MovedAsync(new Network(), server, proxy);

        Assert.NotNull(await Me(session));

        Assert.Equal(new Uri(Moved + "/"), session.Connection!.Endpoint.BaseUri);
        Assert.Equal(Phase.Who, session.Phase);
        Assert.Equal("device-token", store.GetSecret("token"));
    }

    [Fact]
    public async Task AnAnswerTheCallerCanUseAsksNothingMore()
    {
        var server = Kit.Server();
        var (session, _, discovery) = await MovedAsync(new Network(), server, null);
        var asked = server.Requests.Count;

        Assert.NotNull(await Me(session));

        Assert.Equal(["/me"], server.Requests.Skip(asked).Select(r => r.Path));
        Assert.Equal(0, discovery.Browses);
    }

    [Fact]
    public async Task AfterASearchFindsNothingNoneStartsForAWhileThatGrows()
    {
        var time = new ManualTime();
        var discovery = new Found();
        var network = new Network().Serve(Old, Kit.Server());
        var session = Session(network, Store(), discovery, time);
        await LaunchAsync(session);
        network.Drop(Old);

        List<int> browses = [];
        foreach (var wait in new[] { 0, 0, 15, 15, 15, 30, 30 })
        {
            time.Advance(TimeSpan.FromSeconds(wait));
            await Assert.ThrowsAsync<HttpRequestException>(() => Me(session));
            browses.Add(discovery.Browses);
        }
        Assert.Equal([1, 1, 2, 2, 3, 3, 4], browses);
    }

    [Fact]
    public async Task APublicServerIsReachedOnItsOwnNetworkForNowThenGoesBackWhenItAnswersThere()
    {
        var server = Kit.Server();
        var network = new Network().Serve("https://192.168.1.9:8477", server);
        var store = PublicStore();
        var discovery = new Found("192.168.1.9:8477");
        var session = Session(network, store, discovery);
        await LaunchAsync(session);

        Assert.Equal(Phase.Who, session.Phase);
        Assert.Equal(new Uri("https://192.168.1.9:8477/"), session.Connection!.Endpoint.BaseUri);
        Assert.Equal(Pin, session.Connection.Endpoint.Pin);
        Assert.Null(store.Get("server-address"));
        Assert.Equal(Kit.Https + "/", store.Get("server"));
        Assert.Null(store.Get("server-pin"));

        var publicAsks = network.Asked.Count(u => u.Host == "media.example.com");
        await session.RecheckPublicAsync();
        Assert.Equal(publicAsks + 1, network.Asked.Count(u => u.Host == "media.example.com"));
        Assert.Equal(new Uri("https://192.168.1.9:8477/"), session.Connection.Endpoint.BaseUri);

        network.Serve(Kit.Https, server);
        session.SetForeground(false);
        session.SetForeground(true);
        await Kit.Until(() => session.Connection.Endpoint.BaseUri == new Uri(Kit.Https + "/"));
        Assert.Null(session.Connection.Endpoint.Pin);
        Assert.Equal(1, discovery.Browses);
    }

    [Fact]
    public async Task APublicServerReachedLocallyGoesBackToItsPublicAddressWhenTheLocalOneStopsAnswering()
    {
        var server = Kit.Server();
        var network = new Network().Serve("https://192.168.1.9:8477", server);
        var discovery = new Found("192.168.1.9:8477");
        var session = Session(network, PublicStore(), discovery);
        await LaunchAsync(session);
        network.Drop("https://192.168.1.9:8477").Serve(Kit.Https, server);

        Assert.NotNull(await Me(session));

        Assert.Equal(new Uri(Kit.Https + "/"), session.Connection!.Endpoint.BaseUri);
        Assert.Equal(1, discovery.Browses);
        Assert.Equal(Kit.Https, server.Sent("GET", "/me")[^1].Request.RequestUri!.GetLeftPart(UriPartial.Authority));
    }

    [Fact]
    public async Task ASignOutWhileReachedLocallyAsksToSignInAtThePublicAddress()
    {
        var network = new Network().Serve("https://192.168.1.9:8477", Kit.Server());
        var session = Session(network, PublicStore(), new Found("192.168.1.9:8477"));
        await LaunchAsync(session);

        await session.SignOutAsync();

        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.Equal("media.example.com", session.SignIn!.ServerAddress);
    }

    [Fact]
    public async Task ASignInForgetsWhereAServerWasLastFound()
    {
        var server = Kit.Server().Json("POST", "/auth/sign-in", Kit.SignInResult(Kit.Me()), 201);
        var store = new MemoryStore();
        store.Set("server-address", "https://192.168.1.9:8477/");
        var session = Session(new Network().Serve(Kit.Https, server), store, new Found());
        await LaunchAsync(session);
        session.Server.Address = "media.example.com";
        await session.Server.CheckAsync();
        session.SignIn!.Email = "admin@example.test";
        session.SignIn.Password = "correct horse";
        await session.SignIn.SignInCommand.ExecuteAsync(null);

        Assert.Equal(Phase.Who, session.Phase);
        Assert.Null(store.Get("server-address"));
        Assert.Equal(new Uri("https://media.example.com/"), session.Connection!.Endpoint.BaseUri);
    }
}
