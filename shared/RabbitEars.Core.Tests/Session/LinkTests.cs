using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Session;

public class LinkTests
{
    private static readonly Guid LinkId = Guid.CreateVersion7();

    private static string Created(ManualTime time, TimeSpan? lasts = null) =>
        $$"""{"id":"{{LinkId}}","code":"7KQ4-MNP2","pollToken":"poll","link":"https://media.example.com/link?code=7KQ4-MNP2","expiresAt":"{{(time.GetUtcNow() + (lasts ?? TimeSpan.FromMinutes(10))):O}}"}""";

    /// <summary>An Xbox at the Link page of a checked server, its code shown.</summary>
    private static async Task<(AppSession Session, LinkViewModel Link)> Linking(FakeServer server, ManualTime time)
    {
        server.Json("POST", "/device-links", Created(time), 201)
            .On("GET", "/device-links/{id}/qr", _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent([137, 80, 78, 71]) });
        var session = Kit.Session(new Network().Serve(Kit.Https, server), client: Kit.Xbox, time: time);
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = "media.example.com";
        await session.Server.CheckAsync();
        Assert.Equal(Phase.Link, session.Phase);
        var link = session.Link!;
        await Kit.Until(() => link.QrPng is not null && time.HasTimerAt(TimeSpan.FromSeconds(5)));
        return (session, link);
    }

    private static int Polls(FakeServer server) => server.Sent("GET", "/device-links/{id}").Count;

    /// <summary>Moves the clock a second at a time, letting what each second wakes run.</summary>
    private static async Task Pass(ManualTime time, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(5, Kit.Cancel);
        }
    }

    [Fact]
    public async Task AnXboxShowsItsCodeAndSignsInOnceAnAdultApprovesIt()
    {
        var time = new ManualTime();
        var server = Kit.Server().Json("GET", "/device-links/{id}", """{"status":"pending"}""");
        var (session, link) = await Linking(server, time);

        Assert.Equal("7KQ4-MNP2", link.Code);
        Assert.Equal([137, 80, 78, 71], link.QrPng);
        Assert.Equal("media.example.com/link", link.Address);
        Assert.Equal(LinkState.Waiting, link.State);
        Assert.Equal("Waiting for approval. This code expires in 10:00.", link.Status);
        var created = Assert.Single(server.Sent("POST", "/device-links")).Json;
        Assert.Equal("Xbox Series X", created.GetProperty("deviceName").GetString());
        Assert.Null(server.Sent("POST", "/device-links")[0].Authorization());

        await Pass(time, 5);
        await Kit.Until(() => Polls(server) == 1 && time.HasTimerAt(TimeSpan.FromSeconds(10)));
        Assert.Equal("?token=poll", server.Sent("GET", "/device-links/{id}")[0].Query);
        Assert.Equal("Waiting for approval. This code expires in 9:55.", link.Status);

        server.Json("GET", "/device-links/{id}", $$"""{"status":"approved","signIn":{{Kit.SignInResult(Kit.Me())}}}""");
        await Pass(time, 5);
        await Kit.Until(() => session.Phase == Phase.Who);
        Assert.Equal("new-token", session.Store.GetSecret("token"));
    }

    [Theory]
    [InlineData("""{"status":"denied"}""", 200, LinkState.Denied, "This code was turned down.")]
    [InlineData("""{"status":"expired"}""", 200, LinkState.Expired, "This code expired.")]
    [InlineData("""{"code":"not_found","message":"Gone."}""", 404, LinkState.Expired, "This code expired.")]
    [InlineData("""{"code":"client_too_old","message":"Update."}""", 426, LinkState.Failed, "This app needs an update. media.example.com no longer supports this version. Update Rabbit Ears to continue.")]
    public async Task ACodeTurnedDownOrRunOutEndsPollingUntilANewCodeIsAskedFor(string poll, int status, LinkState state, string said)
    {
        var time = new ManualTime();
        var server = Kit.Server().Json("GET", "/device-links/{id}", poll, status);
        var (_, link) = await Linking(server, time);
        await Pass(time, 5);
        await Kit.Until(() => link.State == state);

        Assert.Equal(said, link.Status);
        Assert.True(link.CanRenew);
        await Pass(time, 30);
        Assert.Equal(1, Polls(server));

        link.RenewCommand.Execute(null);
        await Kit.Until(() => server.Sent("POST", "/device-links").Count == 2);
        await Kit.Until(() => link.State == LinkState.Waiting);
    }

    [Fact]
    public async Task APollThatFailsIsAskedLessOftenUntilTheCodeRunsOut()
    {
        var time = new ManualTime();
        var server = Kit.Server().On("GET", "/device-links/{id}", _ => FakeServer.Answer(503));
        server.Json("POST", "/device-links", Created(time, TimeSpan.FromSeconds(30)), 201);
        var session = Kit.Session(new Network().Serve(Kit.Https, server), client: Kit.Xbox, time: time);
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = "media.example.com";
        await session.Server.CheckAsync();
        var link = session.Link!;
        await Kit.Until(() => time.HasTimerAt(TimeSpan.FromSeconds(5)));

        await Pass(time, 5);
        await Kit.Until(() => Polls(server) == 1 && time.HasTimerAt(TimeSpan.FromSeconds(10)));
        await Pass(time, 5);
        await Kit.Until(() => Polls(server) == 2 && time.HasTimerAt(TimeSpan.FromSeconds(20)));
        await Pass(time, 9);
        Assert.Equal(2, Polls(server));
        await Pass(time, 1);
        await Kit.Until(() => Polls(server) == 3);
        await Pass(time, 11);
        await Kit.Until(() => link.State == LinkState.Expired);
        Assert.Equal("This code expired.", link.Status);
    }

    [Fact]
    public void TheWaitAfterFailuresDoublesUpToThirtyTimesTheInterval() =>
        Assert.Equal([5, 5, 10, 20, 40, 80, 150, 150], Enumerable.Range(0, 8).Select(f => LinkViewModel.Wait(f).TotalSeconds));

    [Fact]
    public async Task PollingStopsInTheBackgroundAndGoesOnInTheForeground()
    {
        var time = new ManualTime();
        var server = Kit.Server().Json("GET", "/device-links/{id}", """{"status":"pending"}""");
        var (session, link) = await Linking(server, time);
        session.SetForeground(false);
        await Pass(time, 20);
        Assert.Equal(0, Polls(server));

        session.SetForeground(true);
        await Kit.Until(() => time.HasTimerAt(TimeSpan.FromSeconds(25)));
        await Pass(time, 5);
        await Kit.Until(() => Polls(server) == 1);
        Assert.Single(server.Sent("POST", "/device-links"));
        Assert.Equal(LinkState.Waiting, link.State);
    }

    [Fact]
    public async Task APasswordSignInIsOfferedInstead()
    {
        var time = new ManualTime();
        var (session, link) = await Linking(Kit.Server(), time);
        link.UsePasswordCommand.Execute(null);
        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.True(session.SignIn!.OffersLink);
        session.SignIn.UseCodeCommand.Execute(null);
        Assert.Equal(Phase.Link, session.Phase);
    }
}
