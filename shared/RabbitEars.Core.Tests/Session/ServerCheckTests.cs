using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Tests.Sync;

namespace RabbitEars.Core.Tests.Session;

public class ServerCheckTests
{
    private const string Key = "b2b861aadd582baf747bacf4c4848bbfc2bfc918188a1f79406a1b5adff1b40d";
    private const string Lan = "192.168.1.5";

    private static async Task Check(AppSession session, string address)
    {
        await session.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Server, session.Phase);
        session.Server.Address = address;
        await session.Server.CheckCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task AServerAnsweringOverHttpsGoesToSignInHavingBeenAskedOnlyItsHealth()
    {
        var server = Kit.Server();
        var session = Kit.Session(new Network().Serve(Kit.Https, server));
        await Check(session, "  Media.Example.com/anything ");

        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.Equal("media.example.com", session.SignIn!.ServerAddress);
        Assert.True(session.SignIn.Encrypted);
        Assert.All(server.Requests, r => Assert.Equal("/health", r.Path));
        Assert.All(server.Requests, r => Assert.Null(r.Authorization()));
    }

    [Fact]
    public async Task WithoutHttpsTheKeyTheHandshakePresentsIsPinnedAndKeptAtSignIn()
    {
        var server = Kit.Server().Json("POST", "/auth/sign-in", Kit.SignInResult(Kit.Me()), 201);
        var probed = new List<(string, int)>();
        var store = new MemoryStore();
        var session = Kit.Session(new Network().Serve(Kit.Https + ":8477", server), store, probe: (host, port, _) =>
        {
            probed.Add((host, port));
            return Task.FromResult(Key);
        });
        await Check(session, "media.example.com");

        Assert.Equal([("media.example.com", 8477)], probed);
        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.True(session.SignIn!.Encrypted);
        session.SignIn.Email = "admin@example.test";
        session.SignIn.Password = "correct horse";
        await session.SignIn.SignInCommand.ExecuteAsync(null);

        Assert.Equal(Phase.Who, session.Phase);
        Assert.Equal("https://media.example.com:8477/", store.Get("server"));
        Assert.Equal(Key, store.Get("server-pin"));
        Assert.Equal("new-token", store.GetSecret("token"));
    }

    [Fact]
    public async Task ASignInWhoseServerNamesAnotherKeyIsSignedOutAndNotKept()
    {
        var server = Kit.Server().Json("POST", "/auth/sign-in", Kit.SignInResult(Kit.Me()), 201);
        var store = new MemoryStore();
        var session = Kit.Session(new Network().Serve(Kit.Https + ":8477", server), store, probe: (_, _, _) => Task.FromResult(new string('a', 64)));
        await Check(session, "media.example.com");
        session.SignIn!.Email = "admin@example.test";
        session.SignIn.Password = "correct horse";
        await session.SignIn.SignInCommand.ExecuteAsync(null);

        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.Equal("media.example.com couldn’t prove it’s the server this device first reached, so the sign-in wasn’t kept.", session.SignIn.Error);
        Assert.Null(store.GetSecret("token"));
        Assert.Null(store.Get("server"));
        Assert.Equal("Bearer new-token", Assert.Single(server.Sent("POST", "/auth/sign-out")).Authorization()!.ToString());
    }

    [Fact]
    public async Task ALocalServerAnsweringOnlyPlainHttpIsUsedOnceThePersonAgreesAndMovesToTlsWithItsKey()
    {
        var server = Kit.Server().Json("POST", "/auth/sign-in", Kit.SignInResult(Kit.Me()), 201);
        var network = new Network().Serve($"http://{Lan}:8477", server);
        var store = new MemoryStore();
        var session = Kit.Session(network, store);
        await Check(session, Lan);

        Assert.Equal(Phase.Unencrypted, session.Phase);
        Assert.Equal($"Test at {Lan} answers only over plain HTTP. Anyone on this network could read your password and see what you watch.", session.Server.WarningDetail);
        session.Server.DeclineCommand.Execute(null);
        Assert.Equal(Phase.Server, session.Phase);
        Assert.Null(store.Get("plain-http-servers"));
        Assert.All(server.Requests, r => Assert.Equal("/health", r.Path));

        await session.Server.CheckCommand.ExecuteAsync(null);
        session.Server.ConnectCommand.Execute(null);
        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.False(session.SignIn!.Encrypted);
        Assert.Equal($"http://{Lan}:8477/", store.Get("plain-http-servers"));

        // Signed in, the server's key moves the session to TLS before anything carries the token.
        network.Serve($"https://{Lan}:8477", server);
        session.SignIn.Email = "admin@example.test";
        session.SignIn.Password = "correct horse";
        await session.SignIn.SignInCommand.ExecuteAsync(null);
        Assert.Equal(Phase.Who, session.Phase);
        Assert.Equal($"https://{Lan}:8477/", store.Get("server"));
        Assert.Equal(Key, store.Get("server-pin"));
        Assert.Empty(store.Get("plain-http-servers")!);
        Assert.False(network.TokenSentTo($"http://{Lan}:8477", server));
    }

    [Fact]
    public async Task PlainHttpIsNeverOfferedForAServerOffTheLocalNetwork()
    {
        var plain = Kit.Server();
        var network = new Network().Serve("http://media.example.com:8477", plain);
        var session = Kit.Session(network);
        await Check(session, "media.example.com");

        Assert.Equal(Phase.Server, session.Phase);
        Assert.Equal("media.example.com isn’t answering. Check that the server is running and that this device is online.", session.Server.Error);
        Assert.True(session.Server.CanRetry);
        Assert.Empty(plain.Requests);
        Assert.Throws<Shown>(() => session.Anonymous(new ServerEndpoint(new Uri("http://media.example.com:8477"))));
    }

    [Fact]
    public async Task PlainHttpIsNotOfferedForAHostLastSignedInToSecurely()
    {
        var plain = Kit.Server();
        var store = new MemoryStore();
        store.Set("server", $"https://{Lan}/");
        var session = Kit.Session(new Network().Serve($"http://{Lan}:8477", plain), store);
        await session.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.SignIn, session.Phase);
        session.SignIn!.ChangeServerCommand.Execute(null);
        Assert.Equal(Lan, session.Server.Address);
        await session.Server.CheckAsync();

        Assert.Equal(Phase.Server, session.Phase);
        Assert.NotNull(session.Server.Error);
        Assert.Empty(plain.Requests);
    }

    [Fact]
    public async Task APlainServerNamingAnHttpsPublicAddressThatAnswersIsReachedThere()
    {
        var plain = Kit.Server().Json("GET", "/health", Kit.Health(publicUrl: "https://media.example.com/rabbit"));
        var session = Kit.Session(new Network().Serve($"http://{Lan}:8477", plain).Serve(Kit.Https, Kit.Server()));
        await Check(session, Lan);

        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.Equal("media.example.com", session.SignIn!.ServerAddress);
        Assert.True(session.SignIn.Encrypted);
    }

    [Theory]
    [InlineData("", "Enter a server address, such as media.example.com.")]
    [InlineData("media example", "Enter a server address, such as media.example.com.")]
    [InlineData("nowhere.example.com", "Can’t find nowhere.example.com. Check the spelling.")]
    [InlineData("media.example.com", "Something answered at media.example.com, but it isn’t a Rabbit Ears server.")]
    public async Task ACheckSaysWhyNoServerAnswered(string address, string error)
    {
        var probes = 0;
        var network = new Network()
            .Fail("https://nowhere.example.com", HttpRequestError.NameResolutionError)
            .Serve(Kit.Https, new FakeServer().Json("GET", "/health", "{}"));
        var session = Kit.Session(network, probe: (_, _, _) =>
        {
            probes++;
            return Task.FromException<string>(new IOException("No handshake."));
        });
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = address;
        await session.Server.CheckAsync();

        Assert.Equal(error, session.Server.Error);
        Assert.False(session.Server.CanRetry);
        if (address.StartsWith("nowhere", StringComparison.Ordinal)) Assert.Equal(0, probes);
    }

    [Fact]
    public async Task AHealthCheckGivesUpAfterFiveSeconds()
    {
        var time = new ManualTime();
        var network = new Network().Hold(Kit.Https);
        var session = Kit.Session(network, time: time);
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = "media.example.com";
        var check = session.Server.CheckAsync();
        await Kit.Until(() => network.Asked.Count == 1);
        Assert.Equal("Checking media.example.com…", session.Server.Checking);

        time.Advance(TimeSpan.FromSeconds(4));
        Assert.False(check.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));
        await check;
        Assert.StartsWith("media.example.com isn’t answering.", session.Server.Error);
        Assert.Null(session.Server.Checking);
    }

    [Fact]
    public async Task AnInviteLinkPastedAsTheServerChecksItsServerAndOpensJoin()
    {
        var server = Kit.Server().Json("GET", "/join/7KQ4-MNP2", """{"name":"Sam","invitedBy":"Alex"}""");
        var session = Kit.Session(new Network().Serve(Kit.Https, server));
        await Check(session, "https://media.example.com/join/7kq4-mnp2");

        Assert.Equal(Phase.Join, session.Phase);
        await Kit.Until(() => session.Join!.Step == JoinStep.Account);
        Assert.Equal("Alex invited you to Test", session.Join!.Invited);
        Assert.Equal("Sam", session.Join.Name);
    }

    [Fact]
    public async Task HaveAnInviteCodeChecksTheServerThenOpensJoinWithoutLookingUpACode()
    {
        var server = Kit.Server();
        var session = Kit.Session(new Network().Serve(Kit.Https, server));
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = "media.example.com";
        await session.Server.JoinCommand.ExecuteAsync(null);

        Assert.Equal(Phase.Join, session.Phase);
        Assert.Equal(JoinStep.Code, session.Join!.Step);
        Assert.Equal("", session.Join.Code);
        Assert.Equal("media.example.com", session.Join.ServerAddress);
        Assert.All(server.Requests, r => Assert.Equal("/health", r.Path));
    }

    [Fact]
    public async Task ACheckMadeFromSignInMovesSignInToTheServerChecked()
    {
        const string other = "https://other.example.com";
        var session = Kit.Session(new Network().Serve(Kit.Https, Kit.Server()).Serve(other, Kit.Server()));
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = "media.example.com";
        await session.Server.CheckAsync();
        var first = session.SignIn!;
        first.Email = "admin@example.test";
        first.Password = "correct horse";
        Assert.True(first.SignInCommand.CanExecute(null));
        Assert.Equal("media.example.com", session.Server.Address);

        session.Server.Address = "other.example.com";
        Assert.False(first.SignInCommand.CanExecute(null));
        await session.Server.CheckAsync();

        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.NotSame(first, session.SignIn);
        Assert.Equal("other.example.com", session.SignIn!.ServerAddress);
        Assert.Equal("other.example.com", session.Server.Address);
    }

    [Fact]
    public async Task ACheckMadeFromJoinKeepsTheCodeTypedAndStaysAtJoin()
    {
        const string other = "https://other.example.com";
        var there = Kit.Server();
        var session = Kit.Session(new Network().Serve(Kit.Https, Kit.Server()).Serve(other, there));
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = "media.example.com";
        await session.Server.CheckAsync();
        session.SignIn!.JoinCommand.Execute(null);
        var first = session.Join!;
        first.Code = "7kq4";

        session.Server.Address = "other.example.com";
        await session.Server.CheckAsync();

        Assert.Equal(Phase.Join, session.Phase);
        Assert.NotSame(first, session.Join);
        Assert.Equal("7kq4", session.Join!.Code);
        Assert.Equal(JoinStep.Code, session.Join.Step);
        Assert.Equal("other.example.com", session.Join.ServerAddress);
        Assert.All(there.Requests, r => Assert.Equal("/health", r.Path));
    }

    [Fact]
    public async Task ServersFoundOnTheNetworkAreListedOnceAndAPickChecksIt()
    {
        var session = new AppSession(Kit.Windows, new MemoryStore(), Scratch.Lasting(), new Network().Serve(Kit.Https + ":8477", Kit.Server()))
        {
            Probe = (_, _, _) => Task.FromResult(Key),
            Discovery = new Found(new FoundServer("Media", "media.example.com:8477"), new FoundServer("Media", "media.example.com:8477")),
        };
        await session.LaunchAsync(Kit.Cancel);
        await Kit.Until(() => session.Server.Found.Count == 1);
        Assert.Equal(new FoundServerRow("media.example.com:8477", "Media", "media.example.com:8477"), session.Server.Found[0]);
        Assert.Equal("Media · media.example.com:8477", session.Server.Found[0].Label);

        await session.Server.PickCommand.ExecuteAsync(session.Server.Found[0]);
        Assert.Equal(Phase.SignIn, session.Phase);
    }

    [Theory]
    [InlineData("RABBIT-EARS SERVER 1 8477 Living Room", "Living Room", "10.0.0.2:8477")]
    [InlineData("RABBIT-EARS SERVER 1 9000", "Rabbit Ears", "10.0.0.2:9000")]
    [InlineData("RABBIT-EARS SERVER 2 8477 Later", null, null)]
    [InlineData("RABBIT-EARS SERVER 1 0 Nobody", null, null)]
    [InlineData("HELLO", null, null)]
    public void ADiscoveryReplyNamesItsServerAndPort(string reply, string? name, string? address)
    {
        var found = UdpDiscovery.Parse(reply, System.Net.IPAddress.Parse("10.0.0.2"));
        Assert.Equal(name is null ? null : new FoundServer(name, address!), found);
    }

    private sealed class Found(params FoundServer[] servers) : IServerDiscovery
    {
        public async IAsyncEnumerable<FoundServer> BrowseAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
        {
            foreach (var server in servers) yield return server;
            await Task.Delay(Timeout.Infinite, cancel);
        }
    }
}
