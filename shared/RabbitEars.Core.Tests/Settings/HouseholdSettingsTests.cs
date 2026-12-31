using System.Text.Json.Nodes;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Tests.Session;

namespace RabbitEars.Core.Tests.Settings;

public class HouseholdSettingsTests
{
    private const string OfferId = "01a2cbfa-1111-7000-8000-000000000001";
    private const string SentId = "01a2cbfa-1111-7000-8000-000000000002";

    private const string Offers = $$"""
        {"incoming":[{"id":"{{OfferId}}","profileId":"01a2cbfa-2222-7000-8000-000000000001","profileName":"Ada","profileKind":"kid",
          "fromName":"Sam","fromProfileId":"01a2cbfa-2222-7000-8000-000000000002","householdName":"The Smiths",
          "createdAt":"2026-12-30T12:00:00Z","expiresAt":"2027-01-29T12:00:00Z"}],
         "outgoing":[{"id":"{{SentId}}","profileId":"01a2cbfa-6228-7688-92f6-52fc09e1040d","profileName":"Kit","profileKind":"kid",
          "email":"robin@example.test","fromName":"admin@example.test","fromProfileId":"01a2cbfa-61b6-774f-9e0a-6dc75db45d6d",
          "createdAt":"2026-12-01T12:00:00Z","expiresAt":"2026-12-31T12:00:00Z"}]}
        """;

    private static async Task<(AppSession Session, FakeServer Server, HouseholdSettingsViewModel Household)> Household(
        Action<JsonObject>? me = null, ClientInfo? client = null, string? profile = null)
    {
        var (session, server, _) = await SettingsTests.Settings(me: me, client: client, profile: profile);
        server.Json("GET", "/household/offers", Offers);
        var household = (HouseholdSettingsViewModel)Screens.Create(new HouseholdSettingsRoute(), session);
        await household.AppearAsync();
        return (session, server, household);
    }

    [Fact]
    public async Task ItsOwnAdultSeesWhoIsInItAndRenamesIt()
    {
        var (session, server, household) = await Household(me: me => me["profiles"]!.AsArray().Add(new JsonObject
        {
            ["id"] = "01a2cbfa-3333-7000-8000-000000000001",
            ["name"] = "Robin",
            ["kind"] = "adult",
            ["present"] = true,
        }));
        Assert.True(household.Manages);
        Assert.Equal("admin@example.test", household.Name);
        Assert.Equal(["admin@example.test"], household.Adults.Select(a => a.Name));
        Assert.Equal(["Kit"], household.Kids.Select(k => k.Name));
        Assert.Equal(new Uri("https://media.example.com/#/preferences/household"), household.WebUrl);
        Assert.True(household.OffersShare);
        Assert.False(household.RenameCommand.CanExecute(null));

        server.On("PUT", "/household", sent => FakeServer.Answer(200, $$"""{"id":"01a2cbfa-61b8-753e-a178-42aff495e24e","name":"{{sent.Json.GetProperty("name").GetString()}}"}"""));
        household.NewName = "  The Smiths ";
        await household.RenameCommand.ExecuteAsync(null);

        Assert.Equal("""{"name":"The Smiths"}""", Assert.Single(server.Sent("PUT", "/household")).Json.GetRawText());
        Assert.Equal("The Smiths", household.Name);
        Assert.Equal("The Smiths", session.SignedIn!.Me.Household!.Name);
    }

    [Fact]
    public async Task AVisitorAndTheXboxOnlySeeWhoIsInIt()
    {
        var (_, visitorServer, visiting) = await Household(profile: "Robin", me: me => me["profiles"]!.AsArray().Add(new JsonObject
        {
            ["id"] = "01a2cbfa-3333-7000-8000-000000000001",
            ["name"] = "Robin",
            ["kind"] = "adult",
            ["present"] = true,
        }));
        Assert.False(visiting.Manages);
        Assert.Null(visiting.WebUrl);
        Assert.False(visiting.OffersShare);
        Assert.False(visiting.ShowsOffers);
        Assert.Empty(visitorServer.Sent("GET", "/household/offers"));

        var (_, xboxServer, xbox) = await Household(client: Kit.Xbox);
        Assert.False(xbox.Manages);
        Assert.Equal(["admin@example.test"], xbox.Adults.Select(a => a.Name));
        Assert.Equal(["Kit"], xbox.Kids.Select(k => k.Name));
        Assert.Empty(xboxServer.Sent("GET", "/household/offers"));
    }

    [Fact]
    public async Task OffersEitherWayAreListedAndAnswered()
    {
        var (_, server, household) = await Household();
        Assert.True(household.ShowsOffers);
        var offer = Assert.Single(household.ReceivedOffers);
        Assert.Equal("Ada", offer.Name);
        Assert.Equal("Sam offers to share Ada with your household", offer.Text);
        Assert.Equal("Offers Sent (1)", household.SentOffersTitle);
        var sent = Assert.Single(household.SentOffers);
        Assert.Equal("robin@example.test", sent.Email);
        Assert.Equal($"Kit · Sent {Day("2026-12-01T12:00:00Z")} · Expires {Day("2026-12-31T12:00:00Z")}", sent.Dates);

        server.On("POST", "/household/offers/{id}/accept", _ => FakeServer.Refusal(409, "conflict", "Taken."));
        await household.AcceptOfferCommand.ExecuteAsync(offer);
        Assert.Equal($"/household/offers/{OfferId}/accept", Assert.Single(server.Sent("POST", "/household/offers/{id}/accept")).Path);
        Assert.Equal("Ada can no longer be added.", household.Notice);
        Assert.Null(household.ActionError);

        server.On("POST", "/household/offers/{id}/accept", _ => FakeServer.Refusal(404, "not_found", "Gone."));
        await household.AcceptOfferCommand.ExecuteAsync(offer);
        Assert.Null(household.ActionError);

        server.On("DELETE", "/household/offers/{id}", _ => FakeServer.Answer(204));
        await household.DeclineOfferCommand.ExecuteAsync(offer);
        await household.WithdrawOfferCommand.ExecuteAsync(sent);
        Assert.Equal([$"/household/offers/{OfferId}", $"/household/offers/{SentId}"], server.Sent("DELETE", "/household/offers/{id}").Select(s => s.Path));

        server.On("DELETE", "/household/offers/{id}", _ => FakeServer.Refusal(500, "internal", "Broken."));
        await household.DeclineOfferCommand.ExecuteAsync(offer);
        Assert.Equal("Broken.", household.ActionError);
    }

    [Fact]
    public async Task AProfileIsOfferedByEmailAndTheAnswerNeverSaysWhoseItIs()
    {
        var (_, server, household) = await Household();
        var share = household.CreateShareProfile();
        Assert.Equal(["admin@example.test", "Kit"], share.Profiles.Select(p => p.Label));
        Assert.StartsWith("Offer admin@example.test to an adult in another household by their email.", share.Help);
        share.ProfileId = Kit.KidId();
        Assert.StartsWith("Offer Kit to", share.Help);
        share.Email = "robin@example";
        Assert.False(share.SendCommand.CanExecute(null));
        share.Email = " robin@example.test ";

        server.On("POST", "/household/offers", _ => FakeServer.Refusal(400, "invalid", "Bad."));
        await share.SendCommand.ExecuteAsync(null);
        Assert.Equal(FriendsText.InvalidEmail, share.Error);
        server.On("POST", "/household/offers", _ => FakeServer.Refusal(429, "too_many_requests", "Slow down."));
        await share.SendCommand.ExecuteAsync(null);
        Assert.Equal(FriendsText.TooManyOffers, share.Error);

        server.On("POST", "/household/offers", _ => FakeServer.Answer(201, "{}"));
        await share.SendCommand.ExecuteAsync(null);
        Assert.True(share.Done);
        Assert.Equal(FriendsText.OfferSent, household.Notice);
        var body = server.Sent("POST", "/household/offers")[2].Json;
        Assert.Equal(Kit.KidId(), body.GetProperty("profileId").GetGuid());
        Assert.Equal("robin@example.test", body.GetProperty("email").GetString());
    }

    private static string Day(string at) =>
        TimeZoneInfo.ConvertTime(DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture), TimeZoneInfo.Local)
            .ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
}
