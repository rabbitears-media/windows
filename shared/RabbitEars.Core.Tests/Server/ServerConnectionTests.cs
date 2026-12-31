using RabbitEars.Core.Server;

namespace RabbitEars.Core.Tests.Server;

public class ServerConnectionTests
{
    [Fact]
    public async Task EveryRequestNamesTheClientAndCarriesTheToken()
    {
        var server = Contract.Server("current");
        var connection = server.Connect("t0k");
        await connection.Api.Me.GetAsync(cancellationToken: TestContext.Current.CancellationToken);
        var sent = Assert.Single(server.Sent("GET", "/me")).Request;
        Assert.Equal("windows", sent.Headers.GetValues("X-Client-Name").Single());
        Assert.Equal(ClientInfo.ApiVersion, sent.Headers.GetValues("X-Client-Api-Version").Single());
        Assert.Equal("0.1.0", sent.Headers.GetValues("X-Client-Version").Single());
        Assert.Equal("Test Device", sent.Headers.GetValues("X-Device-Model").Single());
        Assert.Equal("Bearer t0k", sent.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task WithoutATokenNoAuthorizationIsSent()
    {
        var server = Contract.Server("current");
        await server.Connect(token: null).Api.Health.GetAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(Assert.Single(server.Requests).Request.Headers.Authorization);
    }

    [Fact]
    public async Task AnErrorAnswerThrowsTheServersCodeAndIsReported()
    {
        var server = new FakeServer().On("GET", "/me", _ => FakeServer.Refusal(401, "unauthorized", "Sign in again."));
        var connection = server.Connect();
        ApiFailure? reported = null;
        connection.Refused += f => reported = f;
        var failure = await Assert.ThrowsAsync<ApiFailure>(() => connection.Api.Me.GetAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(failure.SignedOut);
        Assert.Equal("Sign in again.", failure.Message);
        Assert.Same(failure, reported);
    }

    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task ABusyAnswerIsSentOnceAndThrownSoTheCallerBacksOff(int status)
    {
        var server = new FakeServer().On("GET", "/me", _ => FakeServer.Refusal(status, "busy"));
        var failure = await Assert.ThrowsAsync<ApiFailure>(() => server.Connect().Api.Me.GetAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(status, failure.Status);
        Assert.Single(server.Sent("GET", "/me"));
    }

    [Fact]
    public async Task ABadRequestKeepsTheFieldsItNames()
    {
        var server = new FakeServer().Json("GET", "/me",
            """{"code":"bad_request","message":"Refused.","fields":[{"field":"groups.0.conditions.2.text","message":"Enter a value."},{"field":3,"message":"x"},{"field":"order.limit","message":"Too many."}]}""", 400);
        var failure = await Assert.ThrowsAsync<ApiFailure>(() => server.Connect().Api.Me.GetAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([new FieldFailure("groups.0.conditions.2.text", "Enter a value."), new FieldFailure("order.limit", "Too many.")], failure.Fields);
    }

    [Fact]
    public async Task AFileGoesUpAsItsBytesWithTheTokenAndAFailureThrows()
    {
        var id = Guid.NewGuid();
        var server = new FakeServer().Json("PUT", "/stations/{id}/image", "{}");
        await server.Connect("t0k").PutBytesAsync($"/api/v2/stations/{id}/image", "PNGDATA"u8.ToArray(), "image/png", TestContext.Current.CancellationToken);
        var sent = Assert.Single(server.Sent("PUT", "/stations/{id}/image"));
        Assert.Equal("PNGDATA", sent.Body);
        Assert.Equal("image/png", sent.Request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("Bearer t0k", sent.Request.Headers.Authorization!.ToString());

        server.On("PUT", "/stations/{id}/image", _ => FakeServer.Refusal(403, "forbidden", "Not yours."));
        var failure = await Assert.ThrowsAsync<ApiFailure>(() =>
            server.Connect().PutBytesAsync($"/api/v2/stations/{id}/image", [1], "image/png", TestContext.Current.CancellationToken));
        Assert.Equal(403, failure.Status);
    }

    [Fact]
    public async Task AProxysPageIsNoSignOut()
    {
        var server = new FakeServer().On("GET", "/me", _ => new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("<html>Log in to the proxy</html>"),
        });
        var failure = await Assert.ThrowsAsync<ApiFailure>(() => server.Connect().Api.Me.GetAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(failure.Code);
        Assert.False(failure.SignedOut);
    }

    [Fact]
    public async Task A426IsTheServerRefusingThisBuild()
    {
        var server = new FakeServer().On("GET", "/me", _ => FakeServer.Refusal(426, "client_too_old"));
        var failure = await Assert.ThrowsAsync<ApiFailure>(() => server.Connect().Api.Me.GetAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(failure.ClientTooOld);
    }

    [Fact]
    public void MediaUrlsResolveAgainstTheMediaBase()
    {
        using var connection = new ServerConnection(new ServerEndpoint(new Uri("https://10.0.0.2:8477"), "ab"), FakeServer.Client, null, new FakeServer());
        Assert.Equal("http://10.0.0.2:8477/streams/k/0/index.m3u8", connection.MediaUri("/streams/k/0/index.m3u8").ToString());
    }
}
