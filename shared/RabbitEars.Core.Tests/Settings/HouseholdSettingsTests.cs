using System.Text.Json.Nodes;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using RabbitEars.Core.Tests.Sync;
using static RabbitEars.Core.Tests.Sync.FriendRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Settings;

public class HouseholdSettingsTests
{
    private static readonly Guid OfferId = Guid.Parse("01a2cbfa-1111-7000-8000-000000000001");
    private static readonly Guid SentId = Guid.Parse("01a2cbfa-1111-7000-8000-000000000002");

    private readonly ManualTime time = new(Now);

    private async Task<(AppSession Session, FakeServer Server, HouseholdSettingsViewModel Household)> Household(
        Action<JsonObject>? me = null, ClientInfo? client = null, string? profile = null, Network? network = null)
    {
        var (session, server, _) = await SettingsTests.Settings(me: me, client: client, profile: profile, time: time, network: network);
        await Commit(session.SignedIn!.Sync.Replica, db =>
        {
            Person(db, Ada, "Ada", "kid");
            Person(db, Cy, "Sam");
            Offer(db, OfferId, Ada, Cy, -2, 28);
            db.Execute("INSERT INTO profile_offer (id, profile_id, from_id, email, created_at, expires_at) VALUES (?1, ?2, ?3, 'robin@example.test', ?4, ?5)", SentId, Kit.KidId(), Admin, Ms(-29), Ms(1));
        }, ("profile_offer", [SentId]));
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

        server.On("PUT", "/household", sent => FakeServer.Answer(200, $$"""{"id":"01a2d45c-70bf-77c6-84a8-c577af02c58a","name":"{{sent.Json.GetProperty("name").GetString()}}"}"""));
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
    public async Task OffersEitherWayAreListedFromTheReplicaWithoutAskingTheServer()
    {
        var (_, server, household) = await Household();
        Assert.True(household.ShowsOffers);
        var offer = Assert.Single(household.ReceivedOffers);
        Assert.Equal("Ada", offer.Name);
        Assert.Equal("Sam offers to share Ada with your household", offer.Text);
        Assert.Equal("Offers Sent (1)", household.SentOffersTitle);
        var sent = Assert.Single(household.SentOffers);
        Assert.Equal("robin@example.test", sent.Email);
        Assert.Equal($"Kit · Sent {Day(Now.AddDays(-29))} · Expires {Day(Now.AddDays(1))}", sent.Dates);
        Assert.Empty(server.Sent("GET", "/household/offers"));
    }

    [Theory]
    [InlineData(204, null, null)]
    [InlineData(404, null, null)]
    [InlineData(409, "Ada can no longer be added.", null)]
    public async Task AcceptingAsksTheServerAndDropsTheOfferWhateverItSays(int status, string? notice, string? error)
    {
        var (_, server, household) = await Household();
        server.On("POST", "/household/offers/{id}/accept", _ => status == 204 ? FakeServer.Answer(204) : FakeServer.Refusal(status, "refused", "No."));

        await household.AcceptOfferCommand.ExecuteAsync(household.ReceivedOffers[0]);

        Assert.Equal($"/household/offers/{OfferId}/accept", Assert.Single(server.Sent("POST", "/household/offers/{id}/accept")).Path);
        Assert.Equal((notice, error), (household.Notice, household.ActionError));
        await Kit.Until(() => household.ReceivedOffers.Count == 0);
    }

    [Fact]
    public async Task AnAcceptTheServerFailsToTakeStaysListedWithItsError()
    {
        var (_, server, household) = await Household();
        server.On("POST", "/household/offers/{id}/accept", _ => FakeServer.Refusal(500, "internal", "Broken."));

        await household.AcceptOfferCommand.ExecuteAsync(household.ReceivedOffers[0]);

        Assert.Equal("Broken.", household.ActionError);
        Assert.Single(household.ReceivedOffers);

        // Offline it stays on, as on Apple's, and says so.
        server.Unreachable = true;
        await household.AcceptOfferCommand.ExecuteAsync(household.ReceivedOffers[0]);
        Assert.Equal("Can’t reach that server.", household.ActionError);
        Assert.True(household.AcceptOfferCommand.CanExecute(household.ReceivedOffers[0]));
        Assert.Single(household.ReceivedOffers);
    }

    [Fact]
    public async Task DecliningAndWithdrawingAreMadeAtOnceAndQueuedWithoutTheServer()
    {
        var (_, server, household) = await Household();

        await household.DeclineOfferCommand.ExecuteAsync(household.ReceivedOffers[0]);
        await household.WithdrawOfferCommand.ExecuteAsync(household.SentOffers[0]);

        await Kit.Until(() => household is { ReceivedOffers.Count: 0, SentOffers.Count: 0 });
        Assert.Null(household.ActionError);
        var actions = await SettingsTests.SentActions(server, 2, time);
        Assert.Equal([("deleteProfileOffer", $"/household/offers/{OfferId}"), ("deleteProfileOffer", $"/household/offers/{SentId}")],
            actions.Select(a => (a.GetProperty("operationId").GetString()!, a.GetProperty("path").GetString()!)));
        Assert.Empty(server.Sent("DELETE", "/household/offers/{id}"));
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
        share.Email = " robin2@example.test ";

        server.On("POST", "/household/offers", _ => FakeServer.Refusal(400, "invalid", "Bad."));
        await share.SendCommand.ExecuteAsync(null);
        Assert.Equal(FriendsText.InvalidEmail, share.Error);
        server.On("POST", "/household/offers", _ => FakeServer.Refusal(429, "too_many_requests", "Slow down."));
        await share.SendCommand.ExecuteAsync(null);
        Assert.Equal(FriendsText.TooManyOffers, share.Error);

        server.On("POST", "/household/offers", _ => FakeServer.Answer(201, "{}"));
        await share.SendCommand.ExecuteAsync(null);
        Assert.True(share.Done, share.Error);
        Assert.Equal(FriendsText.OfferSent, household.Notice);
        var body = server.Sent("POST", "/household/offers")[2].Json;
        Assert.Equal(Kit.KidId(), body.GetProperty("profileId").GetGuid());
        Assert.Equal("robin2@example.test", body.GetProperty("email").GetString());
    }

    [Fact]
    public async Task AnOfferSentWithTheServerUnreachableIsHeldAndQueued()
    {
        var network = new Network();
        var (session, _, household) = await Household(network: network);
        network.Drop(Kit.Https);
        var share = household.CreateShareProfile();
        share.ProfileId = Kit.KidId();
        share.Email = "robin2@example.test";

        await share.SendCommand.ExecuteAsync(null);

        Assert.True(share.Done, share.Error);
        await Kit.Until(() => household.SentOffers.Count == 2);
        var queued = Assert.Single(SyncKit.Queued(session.SignedIn!.Sync.Replica.Folder));
        Assert.Equal(("sendProfileOffer", "POST", "/household/offers"), (queued.Operation, queued.Method, queued.Path));
    }

    [Fact]
    public async Task AnOfferAlreadyStandingForTheProfileAndEmailIsNotSentAgain()
    {
        var (_, server, household) = await Household();
        var share = household.CreateShareProfile();
        share.ProfileId = Kit.KidId();
        share.Email = "robin@example.test";

        await share.SendCommand.ExecuteAsync(null);

        Assert.True(share.Done, share.Error);
        Assert.Empty(server.Sent("POST", "/household/offers"));
    }

    private static string Day(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local)
            .ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
}
