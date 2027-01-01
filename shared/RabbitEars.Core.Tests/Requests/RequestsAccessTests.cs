using RabbitEars.Api.Models;
using RabbitEars.Core.Requests;
using RabbitEars.Core.Server;
using RabbitEars.Core.Tests.Session;
using RabbitEars.Core.Tests.Settings;

namespace RabbitEars.Core.Tests.Requests;

/// <summary>Who is offered Requests, what the screens do when it goes away, and how they read offline.</summary>
public class RequestsAccessTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void RequestsAreOfferedWhileMeSaysSoAndTheServerTakesAWithdrawal(bool requests, bool withdraw, bool offered) =>
        Assert.Equal(offered, RequestsScreenViewModel.Offered(Q.SignIn(new FakeServer(), requests, withdraw)));

    [Fact]
    public void ServerFeaturesNameRequestWithdrawAsTheServerDoes() => Assert.Equal("request-withdraw", ServerFeatures.RequestWithdraw);

    [Fact]
    public async Task ATurnedOffServerReadsNothingAndLeavesTheScreen()
    {
        var server = new FakeServer().Json("GET", "/discover", Q.Rows());
        var signedIn = Q.SignIn(server, requests: false);
        var backs = 0;
        signedIn.Navigator.BackRequested += () => backs++;

        await Q.Shown(new RequestsBrowseViewModel(signedIn));

        Assert.Empty(server.Sent("GET", "/discover"));
        Assert.Equal(1, backs);
    }

    [Fact]
    public async Task AHouseholdEventThatTurnsRequestsOffSendsTheShownScreenBackOnceAndAHiddenOneWhenItIsShownAgain()
    {
        var server = new FakeServer().Json("GET", "/requests", Q.Page()).Json("GET", "/discover", Q.Rows());
        var signedIn = Q.SignIn(server);
        var backs = 0;
        signedIn.Navigator.BackRequested += () => backs++;
        var hidden = await Q.Shown(new RequestsBrowseViewModel(signedIn));
        hidden.Disappear();
        var shown = await Q.Shown(new MyRequestsViewModel(signedIn));

        signedIn.Me = new Me { ActiveProfileId = signedIn.Me.ActiveProfileId, Profiles = signedIn.Me.Profiles, Requests = false };

        Assert.Equal(1, backs);
        shown.Disappear();
        await hidden.AppearAsync();
        Assert.Equal(2, backs);
    }

    [Fact]
    public async Task ARequestsOffAnswerIsHandledNotShownRawAndTurnsTheEntryOff()
    {
        var server = new FakeServer().On("GET", "/discover", _ => FakeServer.Refusal(403, "requests_off", "Requests are off."));
        var signedIn = Q.SignIn(server);
        var backs = 0;
        signedIn.Navigator.BackRequested += () => backs++;

        var browse = await Q.Shown(new RequestsBrowseViewModel(signedIn));

        Assert.Null(browse.Error);
        Assert.False(RequestsScreenViewModel.Offered(signedIn));
        Assert.Equal(1, backs);
    }

    [Fact]
    public async Task OfflineTheScreenSaysNeedsTheServerAndComesBackWhenOneAnswers()
    {
        var server = new FakeServer().Json("GET", "/discover", Q.Rows(("trending", [Q.Title(1)])));
        var signedIn = Q.SignIn(server);
        var browse = await Q.Shown(new RequestsBrowseViewModel(signedIn));
        var heard = new List<string?>();
        browse.PropertyChanged += (_, e) => heard.Add(e.PropertyName);

        await server.ReachAsync(signedIn, false);
        Assert.Equal((false, "Needs the server"), (browse.Online, browse.ServerNote));
        Assert.Contains(nameof(RequestsScreenViewModel.Online), heard);

        await server.ReachAsync(signedIn, true);
        Assert.Equal((true, null), (browse.Online, browse.ServerNote));
    }

    [Fact]
    public async Task TheServersHouseholdEventReadsMeAgainAndARequestsScreenLeavesOnceItSaysOff()
    {
        var (session, server, _) = await SettingsTests.Settings(me: m => m["requests"] = true);
        server.Json("GET", "/discover", Q.Rows());
        var signedIn = session.SignedIn!;
        var backs = 0;
        signedIn.Navigator.BackRequested += () => backs++;
        var browse = (RequestsBrowseViewModel)Screens.Create(new RequestsRoute(), session);
        await browse.AppearAsync();
        Assert.True(RequestsScreenViewModel.Offered(signedIn));

        server.Json("GET", "/me", Kit.Me("current", m => m["requests"] = false));
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Household });

        await Kit.Until(() => backs == 1);
        Assert.False(RequestsScreenViewModel.Offered(signedIn));
    }
}
