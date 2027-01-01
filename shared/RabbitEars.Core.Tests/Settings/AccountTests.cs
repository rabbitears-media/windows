using System.Text.Json.Nodes;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Tests.Session;

namespace RabbitEars.Core.Tests.Settings;

/// <summary>An adult's own account in Settings: PIN, Leave this household, Delete account and Admin.</summary>
public class AccountTests
{
    private static readonly Guid VisitorId = Guid.Parse("01a2cbfa-0000-7000-8000-000000000001");

    /// <summary>Robin, an adult of another household visiting this one.</summary>
    private static void Visitor(JsonObject me) => me["profiles"]!.AsArray().Add(new JsonObject
    {
        ["id"] = VisitorId.ToString(),
        ["name"] = "Robin",
        ["kind"] = "adult",
        ["isAdmin"] = false,
        ["present"] = true,
        ["hasPin"] = false,
    });

    [Fact]
    public async Task WhatIsOfferedFollowsTheAppTheProfileAndWhoseHouseholdItIs()
    {
        var (_, _, admin) = await SettingsTests.Settings();
        Assert.True(admin.OffersPin);
        Assert.False(admin.OffersLeave);
        Assert.True(admin.OffersDeleteAccount);
        Assert.Equal(new Uri("https://media.example.com/admin/"), admin.AdminUrl);
        Assert.True(admin.OffersFriends);
        Assert.True(admin.OffersHousehold);

        var (_, _, visitor) = await SettingsTests.Settings(me: Visitor, profile: "Robin");
        Assert.False(visitor.OffersPin);
        Assert.True(visitor.OffersLeave);
        Assert.Null(visitor.AdminUrl);

        var (_, _, kid) = await SettingsTests.Settings(kid: true);
        Assert.False(kid.OffersPin || kid.OffersLeave || kid.OffersDeleteAccount || kid.OffersFriends || kid.OffersHousehold);
        Assert.Null(kid.AdminUrl);

        var (_, _, xbox) = await SettingsTests.Settings(client: Kit.Xbox);
        Assert.False(xbox.OffersPin || xbox.OffersLeave || xbox.OffersDeleteAccount || xbox.OffersFriends);
        Assert.Null(xbox.AdminUrl);
        Assert.True(xbox.OffersHousehold);
    }

    [Fact]
    public async Task AnAdultSetsTheirOwnPinOnceItIsConfirmedAndRemovesIt()
    {
        var (session, server, settings) = await SettingsTests.Settings();
        server.On("PUT", "/profiles/{id}/pin", _ => FakeServer.Answer(204)).On("DELETE", "/profiles/{id}/pin", _ => FakeServer.Answer(204));
        var pin = settings.CreatePin();
        Assert.Equal("Set a PIN for admin@example.test", pin.Title);
        Assert.Equal("Four digits, asked for when switching to admin@example.test on any device.", pin.Detail);
        Assert.False(pin.RemoveCommand.CanExecute(null));
        pin.Pin = "12a4";
        pin.Confirmation = "12a4";
        Assert.False(pin.SaveCommand.CanExecute(null));
        pin.Pin = "1234";
        Assert.Equal("PINs don’t match.", pin.ConfirmationError);
        pin.Confirmation = "1234";
        Assert.Null(pin.ConfirmationError);

        server.Json("GET", "/me", Kit.Me("current", me => me["profiles"]![0]!["hasPin"] = true));
        await pin.SaveCommand.ExecuteAsync(null);
        Assert.True(pin.Done);
        var put = Assert.Single(server.Sent("PUT", "/profiles/{id}/pin"));
        Assert.Equal($"/profiles/{Kit.ActiveId()}/pin", put.Path);
        Assert.Equal("""{"pin":"1234"}""", put.Json.GetRawText());
        Assert.True(session.SignedIn!.Profile.HasPin);

        var change = settings.CreatePin();
        Assert.Equal("Change admin@example.test’s PIN", change.Title);
        server.Json("GET", "/me", Kit.Me("current", me => me["profiles"]![0]!["hasPin"] = false));
        await change.RemoveCommand.ExecuteAsync(null);
        Assert.Single(server.Sent("DELETE", "/profiles/{id}/pin"));
        Assert.False(session.SignedIn.Profile.HasPin);
    }

    [Fact]
    public async Task APinTheServerRefusesIsSaidAndNotKept()
    {
        var (session, server, settings) = await SettingsTests.Settings();
        server.On("PUT", "/profiles/{id}/pin", _ => FakeServer.Refusal(403, "forbidden", "Not yours to change."));
        var pin = settings.CreatePin();
        pin.Pin = pin.Confirmation = "1234";

        await pin.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Not yours to change.", pin.Error);
        Assert.False(pin.Done);
        Assert.False(session.SignedIn!.Profile.HasPin);

        // Offline it stays on, as on every other client, and says so.
        server.Unreachable = true;
        await pin.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Can’t reach that server.", pin.Error);
        Assert.True(session.SignedIn.Offline);
        Assert.True(pin.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task AVisitorLeavingOnAnotherAdultsDeviceGoesBackToWhosWatching()
    {
        var (session, server, settings) = await SettingsTests.Settings(me: Visitor, profile: "Robin");
        server.On("DELETE", "/profiles/{id}", _ => FakeServer.Answer(204)).Json("GET", "/me", Kit.Me());

        await settings.LeaveCommand.ExecuteAsync(null);
        Assert.Equal($"/profiles/{VisitorId}", Assert.Single(server.Sent("DELETE", "/profiles/{id}")).Path);
        Assert.Equal(Phase.Who, session.Phase);
        Assert.DoesNotContain(session.Who!.Profiles, p => p.Name == "Robin");
        Assert.Empty(server.Sent("POST", "/auth/sign-out"));
    }

    [Fact]
    public async Task AVisitorLeavingOnTheirOwnDeviceSignsItOut()
    {
        var (session, server, settings) = await SettingsTests.Settings(me: me =>
        {
            me["account"]!["present"] = true;
            me["profiles"]![0]!["present"] = true;
        });
        server.On("DELETE", "/profiles/{id}", _ => FakeServer.Answer(204));
        Assert.True(settings.OffersLeave);

        await settings.LeaveCommand.ExecuteAsync(null);
        Assert.Equal($"/profiles/{Kit.ActiveId()}", Assert.Single(server.Sent("DELETE", "/profiles/{id}")).Path);
        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.Null(session.Store.GetSecret("token"));
    }

    [Fact]
    public async Task ALeaveTheServerRefusesIsSaid()
    {
        var (session, server, settings) = await SettingsTests.Settings(me: Visitor, profile: "Robin");
        server.On("DELETE", "/profiles/{id}", _ => FakeServer.Refusal(409, "conflict", "Not now."));

        await settings.LeaveCommand.ExecuteAsync(null);
        Assert.Equal("Not now.", settings.SaveError);
        Assert.Equal(Phase.Ready, session.Phase);

        server.Unreachable = true;
        await settings.LeaveCommand.ExecuteAsync(null);
        Assert.Equal("Can’t reach that server.", settings.SaveError);
        Assert.True(settings.LeaveCommand.CanExecute(null));
        Assert.Equal(Phase.Ready, session.Phase);
    }

    [Fact]
    public async Task DeletingTheAccountSaysWhatGoesChecksThePasswordAndSignsOut()
    {
        var (session, server, settings) = await SettingsTests.Settings();
        server.Json("GET", "/me/deletion", """{"outcome":"household","kidNames":["Mia","Leo","Ada"]}""")
            .On("POST", "/me/deletion", _ => FakeServer.Refusal(403, "forbidden", "Forbidden."));
        var delete = settings.CreateDeleteAccount();
        Assert.True(delete.IsLoading);
        await delete.LoadAsync();

        Assert.False(delete.IsLoading);
        Assert.True(delete.Allowed);
        Assert.EndsWith("You are the household’s only adult, so the household goes too, with Mia, Leo and Ada and everything of theirs.", delete.Summary);
        Assert.False(delete.DeleteCommand.CanExecute(null));
        delete.Password = "my password";
        await delete.DeleteCommand.ExecuteAsync(null);
        Assert.Equal("The current password is wrong.", delete.Error);
        Assert.Equal(Phase.Ready, session.Phase);

        server.On("POST", "/me/deletion", _ => FakeServer.Answer(204));
        await delete.DeleteCommand.ExecuteAsync(null);
        Assert.True(delete.Done);
        Assert.Equal("my password", server.Sent("POST", "/me/deletion")[1].Json.GetProperty("password").GetString());
        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.Null(session.Store.GetSecret("token"));
    }

    [Fact]
    public async Task AnOutcomeThisBuildDoesNotKnowOffersNoDeletion()
    {
        var (_, server, settings) = await SettingsTests.Settings();
        server.Json("GET", "/me/deletion", """{"outcome":"someday"}""");
        var delete = settings.CreateDeleteAccount();
        await delete.LoadAsync();

        Assert.False(delete.Allowed);
        Assert.Equal("This version of the app can’t delete your account. Update the app to delete it.", delete.Summary);
    }

    [Fact]
    public void EachOutcomeSaysWhatGoesWithTheAccount()
    {
        const string What = "This deletes your account for good, with your watch history, your playlists and the stations that play them, "
            + "and your stations, and signs out every device signed in as you. It cannot be undone.";
        Assert.Equal(
            ("You are the server’s only admin, so your account stays until you make another account an admin in the admin console.", false),
            DeleteAccountViewModel.Describe(new AccountDeletion { Outcome = AccountDeletion_outcome.Refused }));
        Assert.Equal(
            ($"{What} The household stays, with its kids, and Sam becomes its owner.", true),
            DeleteAccountViewModel.Describe(new AccountDeletion { Outcome = AccountDeletion_outcome.Transfer, NewOwnerName = "Sam" }));
        Assert.Equal(
            ($"{What} The household stays, with its kids, and another adult becomes its owner.", true),
            DeleteAccountViewModel.Describe(new AccountDeletion { Outcome = AccountDeletion_outcome.Transfer }));
        Assert.Equal(
            ($"{What} You are the household’s only adult, so the household goes too.", true),
            DeleteAccountViewModel.Describe(new AccountDeletion { Outcome = AccountDeletion_outcome.Household }));
        Assert.Equal(
            ($"{What} You are the household’s only adult, so the household goes too, with Mia and Leo and everything of theirs.", true),
            DeleteAccountViewModel.Describe(new AccountDeletion { Outcome = AccountDeletion_outcome.Household, KidNames = ["Mia", "Leo"] }));
        Assert.Equal(
            ($"{What} The household stays as it is.", true),
            DeleteAccountViewModel.Describe(new AccountDeletion { Outcome = AccountDeletion_outcome.Account }));
    }
}
