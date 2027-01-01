using System.Text.Json.Nodes;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Session;

public class DeepLinkSessionTests
{
    private const string Item = "01a2c383-0000-7000-8000-000000000007";

    private static string Link(Guid? profile) => $"rabbit-ears://play/{Item}" + (profile is { } id ? $"?profile={id}" : "");

    private static AppSession Session(FakeServer? server = null) =>
        Kit.Session(new Network().Serve(Kit.Https, server ?? Kit.Server()), Kit.SignedInStore(), Kit.Xbox);

    [Fact]
    public async Task ALinkIsHeldUntilBrowsingAndALaterOneReplacesIt()
    {
        var session = Session();
        await session.OpenAsync("rabbit-ears://nope/7");
        Assert.Null(session.PendingLink);
        await session.OpenAsync(Link(null));
        await session.OpenAsync(Link(Kit.KidId()));
        Assert.Equal(Kit.KidId(), session.PendingLink?.ProfileId);
        Assert.Null(session.TakeLink());
    }

    [Fact]
    public async Task ALinkedProfileWithoutAPinIsPickedWithoutWhosWatching()
    {
        var session = Session();
        await session.OpenAsync(Link(Kit.KidId()));
        await session.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Ready, session.Phase);
        Assert.Equal(Kit.KidId(), session.SignedIn!.ProfileId);
        Assert.Equal(Guid.Parse(Item), session.TakeLink()?.ItemId);
        Assert.Null(session.TakeLink());
    }

    [Fact]
    public async Task ALinkedProfileWithAPinLeavesWhosWatching()
    {
        var session = Session(Kit.Server().Json("GET", "/me", Kit.Me(change: KidHasPin)));
        await session.OpenAsync(Link(Kit.KidId()));
        await session.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Who, session.Phase);
        Assert.NotNull(session.PendingLink);
    }

    [Fact]
    public async Task ALinkArrivingAtWhosWatchingPicksItsProfile()
    {
        var session = Session();
        await session.LaunchAsync(Kit.Cancel);
        Assert.Equal(Phase.Who, session.Phase);
        await session.OpenAsync(Link(Kit.KidId()));
        Assert.Equal(Phase.Ready, session.Phase);
        Assert.Equal(Kit.KidId(), session.SignedIn!.ProfileId);
    }

    [Fact]
    public async Task ALinkForAnotherProfileNeverSwitches()
    {
        var session = Session();
        await session.LaunchAsync(Kit.Cancel);
        var other = session.Who!.Profiles.First(p => p.Id != Kit.KidId());
        await session.Who.ChooseCommand.ExecuteAsync(other);
        await session.OpenAsync(Link(Kit.KidId()));
        Assert.Equal(other.Id, session.SignedIn!.ProfileId);
        Assert.Equal(Kit.KidId(), session.TakeLink()?.ProfileId);
    }

    private static void KidHasPin(JsonObject me)
    {
        foreach (var profile in me["profiles"]!.AsArray())
            if (profile!["name"]!.GetValue<string>() == "Kit") profile["hasPin"] = true;
    }
}
