using System.Text.Json.Nodes;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Session;

public class WhoTests
{
    private static async Task<(AppSession Session, FakeServer Server, WhoViewModel Who)> Who(Action<JsonObject>? kit = null)
    {
        var server = Kit.Server().Json("GET", "/me", Kit.Me(change: me =>
        {
            foreach (var p in me["profiles"]!.AsArray())
                if ((string?)p!["name"] == "Kit") kit?.Invoke(p.AsObject());
        }));
        var session = Kit.Session(new Network().Serve(Kit.Https, server), Kit.SignedInStore());
        await session.LaunchAsync(Kit.Cancel);
        return (session, server, session.Who!);
    }

    [Fact]
    public async Task ProfilesShowWithTheirInitialColorAndWhetherTheyHaveAPin()
    {
        var (_, _, who) = await Who(kid => kid["hasPin"] = true);
        var kid = who.Profiles.Single(p => p.Name == "Kit");
        Assert.Equal(new ProfileRow(Kit.KidId(), "Kit", "K", "#2E6B5B", null, true, "Kit, PIN required"), kid);
    }

    [Fact]
    public async Task APinIsTypedOnThePadAndAWrongOneIsSaidAndCleared()
    {
        var (session, server, who) = await Who(kid => kid["hasPin"] = true);
        var kid = who.Profiles.Single(p => p.Name == "Kit");
        await who.ChooseCommand.ExecuteAsync(kid);
        Assert.Equal(kid, who.PinProfile);
        Assert.Equal("Enter Kit’s PIN", who.PinTitle);
        Assert.Empty(server.Sent("POST", "/profiles/{id}/unlock"));

        server.On("POST", "/profiles/{id}/unlock", _ => FakeServer.Refusal(403, "forbidden", "Wrong PIN."));
        foreach (var d in "12x3") await who.TypeDigitCommand.ExecuteAsync(d.ToString());
        Assert.Equal(3, who.PinCount);
        Assert.Equal("PIN, 3 of 4 digits entered", who.PinAccessibleName);
        who.DeleteDigitCommand.Execute(null);
        foreach (var d in "34") await who.TypeDigitCommand.ExecuteAsync(d.ToString());
        Assert.Equal("1234", Assert.Single(server.Sent("POST", "/profiles/{id}/unlock")).Json.GetProperty("pin").GetString());
        Assert.Equal("Wrong PIN.", who.PinError);
        Assert.Equal(0, who.PinCount);

        server.On("POST", "/profiles/{id}/unlock", _ => FakeServer.Answer(204));
        foreach (var d in "4321") await who.TypeDigitCommand.ExecuteAsync(d.ToString());
        Assert.Equal(Phase.Ready, session.Phase);
        Assert.Equal(Kit.KidId(), session.SignedIn!.ProfileId);
    }

    [Fact]
    public async Task TheOpenPadShowsNoStandingHelpAndOnlyPinErrorsShareItsSlot()
    {
        Assert.Null(typeof(WhoViewModel).GetField("PinHelp"));
        var (_, _, who) = await Who(kid => kid["hasPin"] = true);
        await who.ChooseCommand.ExecuteAsync(who.Profiles.Single(p => p.Name == "Kit"));
        Assert.Null(who.PinError);
    }

    [Fact]
    public async Task TooManyWrongPinsTurnTheDigitsOff()
    {
        var (_, server, who) = await Who(kid => kid["hasPin"] = true);
        await who.ChooseCommand.ExecuteAsync(who.Profiles.Single(p => p.Name == "Kit"));
        server.On("POST", "/profiles/{id}/unlock", _ => FakeServer.Refusal(429, "pin_locked", "Locked."));
        foreach (var d in "1111") await who.TypeDigitCommand.ExecuteAsync(d.ToString());

        Assert.True(who.PinLocked);
        Assert.Equal("Too many tries. Try again in 15 minutes.", who.PinError);
        await who.TypeDigitCommand.ExecuteAsync("1");
        Assert.Equal(0, who.PinCount);
    }

    [Fact]
    public async Task AProfileTheServerSaysIsLockedOpensLockedAndOneNeedingAPinOpensThePad()
    {
        var (_, server, who) = await Who(kid =>
        {
            kid["hasPin"] = true;
            kid["pinLocked"] = true;
        });
        await who.ChooseCommand.ExecuteAsync(who.Profiles.Single(p => p.Name == "Kit"));
        Assert.True(who.PinLocked);
        who.CancelPinCommand.Execute(null);
        Assert.Null(who.PinProfile);

        server.On("POST", "/profiles/{id}/unlock", _ => FakeServer.Refusal(403, "pin_required", "PIN required."));
        var adult = who.Profiles.First(p => !p.HasPin);
        await who.ChooseCommand.ExecuteAsync(adult);
        Assert.Equal(adult, who.PinProfile);
    }
}
