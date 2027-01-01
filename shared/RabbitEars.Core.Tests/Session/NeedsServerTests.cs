using RabbitEars.Core.Live;
using RabbitEars.Core.Session;
using RabbitEars.Core.Tests.Browse;

namespace RabbitEars.Core.Tests.Session;

/// <summary>What needs the server is off while a request has just found no server, and on again once one answers.</summary>
public class NeedsServerTests
{
    [Fact]
    public async Task OnlyARequestThatGetsNoAnswerMakesTheSignInOfflineAndOneThatIsAnsweredEndsIt()
    {
        var server = new FakeServer();
        var signedIn = B.SignIn(server);
        var heard = 0;
        using var follow = signedIn.OnReach(() => heard++);
        Assert.True(signedIn.Answered);

        await server.ReachAsync(signedIn, false);
        Assert.True(signedIn.Offline);
        Assert.False(signedIn.Answered);
        Assert.False(signedIn.Plays(B.Id(10)));

        await server.ReachAsync(signedIn, true);
        Assert.False(signedIn.Offline);
        Assert.True(signedIn.Answered);
        Assert.True(signedIn.Plays(B.Id(10)));
        Assert.Equal(2, heard);
    }

    [Fact]
    public void BeforeTheServerFirstAnswersNothingIsOffYetNothingIsAnswered()
    {
        var server = new FakeServer();
        var signedIn = B.SignIn(server);
        var connection = server.Connect();
        var fresh = new SignedIn
        {
            Server = connection,
            Sync = signedIn.Sync,
            Features = signedIn.Features,
            Me = signedIn.Me,
            Live = new LiveEvents(connection.Api),
            Navigator = new Navigator(),
            Store = new MemoryStore(),
        };

        Assert.Null(connection.Reached);
        Assert.False(fresh.Offline);
        Assert.False(fresh.Answered);
        Assert.True(fresh.Plays(B.Id(10)));
    }
}
