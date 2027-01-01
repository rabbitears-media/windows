using System.Text.Json.Nodes;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Tests.Session;

namespace RabbitEars.Core.Tests.Settings;

public class SettingsTests
{
    public static TheoryData<string> Sets => [.. Contract.Sets];

    /// <summary>Settings for the adult browsing, over the set's server answering Me as changed.</summary>
    internal static async Task<(AppSession Session, FakeServer Server, SettingsViewModel Settings)> Settings(
        string set = "current", Action<JsonObject>? me = null, bool kid = false, ClientInfo? client = null, string? profile = null, TimeProvider? time = null)
    {
        var server = Kit.Server(set).Json("GET", "/me", Kit.Me(set, me));
        var session = Kit.Session(new Network().Serve(Kit.Https, server), Kit.SignedInStore(), client, time);
        await session.LaunchAsync(Kit.Cancel);
        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Name == (profile ?? (kid ? "Kit" : "admin@example.test"))));
        var settings = new SettingsViewModel(session);
        await settings.AppearAsync();
        return (session, server, settings);
    }

    [Theory]
    [MemberData(nameof(Sets))]
    public async Task AChangeIsSavedAloneAndTheServersAnswerTakesItsPlaceInMe(string set)
    {
        var (session, server, settings) = await Settings(set);
        Assert.True(settings.Autoplay);
        var changed = 0;
        session.SignedIn!.MeChanged += () => changed++;
        settings.Autoplay = false;

        await Kit.Until(() => changed == 1);
        var body = Assert.Single(server.Sent("PUT", "/profiles/{id}/preferences")).Json;
        Assert.Equal("""{"autoplay":false}""", body.GetRawText());
        Assert.Equal(Kit.ActiveId(set), session.SignedIn.Profile.Id);
    }

    [Fact]
    public async Task TheAvatarPreviewShowsThePictureOrTheInitial()
    {
        var (_, _, settings) = await Settings(me: me =>
        {
            foreach (var p in me["profiles"]!.AsArray())
                if ((string?)p!["name"] == "admin@example.test") p["avatarUrl"] = "/avatars/admin";
        });
        Assert.Equal("/avatars/admin", settings.AvatarUrl);
        Assert.Equal("A", settings.Initial);
        var (_, _, kid) = await Settings(kid: true);
        Assert.Null(kid.AvatarUrl);
        Assert.Equal("K", kid.Initial);
    }

    [Fact]
    public async Task AChangeTheServerRefusesIsSaidAndPutBack()
    {
        var (_, server, settings) = await Settings();
        server.On("PUT", "/profiles/{id}/preferences", _ => FakeServer.Refusal(403, "forbidden", "Not yours to change."));
        settings.SkipForwardSeconds = 30;

        await Kit.Until(() => settings.SaveError is not null);
        Assert.Equal("Not yours to change.", settings.SaveError);
        Assert.Equal(10, settings.SkipForwardSeconds);
    }

    [Fact]
    public async Task WhatIsOfferedFollowsTheServerAndTheProfile()
    {
        var (_, _, adult) = await Settings();
        Assert.True(adult.IsAdult);
        Assert.False(adult.ShowsSegments);
        Assert.False(adult.OffersGravatar);
        Assert.True(adult.ShowsColors);
        Assert.True(adult.OffersChangePassword);
        Assert.True(adult.OffersLinkTv);
        Assert.Equal("This PC", adult.DeviceTitle);

        var (_, _, offered) = await Settings(me: me =>
        {
            me["skipSegments"] = true;
            me["gravatar"] = true;
        });
        Assert.True(offered.ShowsSegments);
        Assert.True(offered.OffersGravatar);
        Assert.False(offered.ShowsColors);

        var (_, _, kid) = await Settings(kid: true, me: me => me["gravatar"] = true);
        Assert.False(kid.IsAdult);
        Assert.False(kid.OffersGravatar);
        Assert.False(kid.OffersChangePassword);

        var (_, _, xbox) = await Settings(client: Kit.Xbox);
        Assert.False(xbox.OffersLinkTv);
        Assert.Equal("This Xbox", xbox.DeviceTitle);
    }

    [Fact]
    public async Task HomeRowsMoveAndSwitchAndARowThisBuildDoesNotKnowRefusesTheSave()
    {
        var (_, server, settings) = await Settings();
        Echo(server);
        Assert.Equal(["Next up", "On now", "Occasions", "Recently added", "New from your channels"], settings.HomeRows.Select(r => r.Label));
        settings.MoveHomeRowDownCommand.Execute(settings.HomeRows[0]);
        settings.ToggleHomeRowCommand.Execute(settings.HomeRows[4]);

        await Kit.Until(() => server.Sent("PUT", "/profiles/{id}/preferences").Count == 2);
        Assert.Equal(
            """{"homeRows":[{"enabled":true,"kind":"on_now"},{"enabled":true,"kind":"next_up"},{"enabled":true,"kind":"occasion"},{"enabled":true,"kind":"recently_added"},{"enabled":false,"kind":"new_videos"}]}""",
            server.Sent("PUT", "/profiles/{id}/preferences")[1].Json.GetRawText());

        var (_, later, refused) = await Settings(me: me => me["profiles"]![0]!["homeRows"]!.AsArray().Add(new JsonObject { ["kind"] = "someday", ["enabled"] = true }));
        Assert.Equal(5, refused.HomeRows.Count);
        refused.ToggleHomeRowCommand.Execute(refused.HomeRows[0]);
        Assert.Equal(SettingsViewModel.UnknownHomeRows, refused.SaveError);
        Assert.Empty(later.Sent("PUT", "/profiles/{id}/preferences"));
    }

    [Fact]
    public async Task LanguagesAreNamedAndDefaultComesFirst()
    {
        var (_, server, settings) = await Settings();
        server.Json("GET", "/track-languages", """{"audio":["fre","eng"],"subtitle":["pt-BR"]}""");
        await settings.ReloadAsync();

        Assert.Equal(["Default", "English", "French"], settings.AudioLanguages.Select(c => c.Label));
        Assert.Equal(["", "eng", "fre"], settings.AudioLanguages.Select(c => c.Value));
        Assert.Equal(["Default", "Portuguese (Brazil)"], settings.SubtitleLanguages.Select(c => c.Label));
        settings.AudioLanguage = "fre";
        await Kit.Until(() => server.Sent("PUT", "/profiles/{id}/preferences").Count == 1);
        Assert.Equal("""{"audioLanguage":"fre"}""", server.Sent("PUT", "/profiles/{id}/preferences")[0].Json.GetRawText());
    }

    [Fact]
    public async Task RememberProfileAndSkipPinAreKeptOnThisDevice()
    {
        var (session, server, settings) = await Settings();
        Assert.True(settings.RememberProfile);
        settings.RememberProfile = false;
        settings.SkipPin = false;

        Assert.Equal(new ProfileMemory(false, false, Kit.ActiveId()), session.Memory);
        Assert.Empty(server.Sent("PUT", "/profiles/{id}/preferences"));
    }

    [Fact]
    public async Task AboutNamesTheAppAndTheServer()
    {
        var (_, _, settings) = await Settings();
        Assert.Equal(
            [new("App", "0.1.0"), new("Server", "Test"), new("Server address", "media.example.com"), new("Server version", "0.63.0"), new AboutRow("Built for API", "0.63.0")],
            settings.About);
    }

    [Fact]
    public async Task AServerVersionLastReadIsShownWhenHealthDoesNotAnswerAndNeverForAnotherServer()
    {
        var store = Kit.SignedInStore();
        var first = Kit.Session(new Network().Serve(Kit.Https, Kit.Server().Json("GET", "/health", Kit.Health("0.62.0"))), store);
        await first.LaunchAsync(Kit.Cancel);
        Assert.Equal("0.62.0", store.Get("server-version"));

        var silent = Kit.Server().On("GET", "/health", _ => FakeServer.Answer(503));
        var later = Kit.Session(new Network().Serve(Kit.Https, silent), store);
        await later.LaunchAsync(Kit.Cancel);
        await later.Who!.ChooseCommand.ExecuteAsync(later.Who.Profiles.First(p => p.Name == "admin@example.test"));
        var settings = new SettingsViewModel(later);

        Assert.Equal("0.62.0", settings.About.Single(r => r.Label == "Server version").Value);
        Assert.Null(later.Known(later.SignedIn!.Server.Endpoint));
        Assert.Equal("Unknown", SettingsViewModel.AboutRows(later, ServerEndpoint.FromInput("other.example.com")!).Single(r => r.Label == "Server version").Value);
    }

    [Fact]
    public async Task APasswordChangeChecksTheNewOneAndSaysWhenTheCurrentOneIsWrong()
    {
        var (session, server, settings) = await Settings();
        var change = settings.CreateChangePassword();
        change.Current = "old password";
        change.New = "short";
        Assert.Equal("Use at least 12 characters.", change.NewError);
        Assert.False(change.SaveCommand.CanExecute(null));
        change.New = change.Confirmation = "a new long password";

        server.On("PUT", "/me/password", _ => FakeServer.Refusal(403, "forbidden", "Forbidden."));
        await change.SaveCommand.ExecuteAsync(null);
        Assert.Equal("The current password is wrong.", change.Error);
        Assert.Equal(Phase.Ready, session.Phase);

        server.On("PUT", "/me/password", _ => FakeServer.Answer(204));
        await change.SaveCommand.ExecuteAsync(null);
        Assert.True(change.Done);
        var body = server.Sent("PUT", "/me/password")[1].Json;
        Assert.Equal("old password", body.GetProperty("currentPassword").GetString());
        Assert.Equal("a new long password", body.GetProperty("newPassword").GetString());
    }

    [Fact]
    public async Task ATvsCodeIsLookedUpAsTypedAndLinkedOrTurnedAway()
    {
        var (_, server, settings) = await Settings();
        var now = DateTimeOffset.UtcNow;
        server.Json("GET", "/link/7KQ4-MNP2", $$"""{"deviceName":"Living Room Roku","platform":"roku","fromHomeNetwork":false,"createdAt":"{{now.AddMinutes(-2):O}}","expiresAt":"{{now.AddMinutes(8).AddSeconds(-30):O}}"}""")
            .Json("POST", "/link/7KQ4-MNP2/approve", """{"status":"approved"}""");
        var link = settings.CreateLinkTv();
        link.Code = "7kq4mnp";
        Assert.Equal("7KQ4-MNP", link.Code);
        Assert.Empty(server.Sent("GET", "/link/{id}"));
        link.Code = "7kq4mnp2";

        await Kit.Until(() => link.Step == LinkTvStep.Found);
        Assert.Equal("Living Room Roku", link.DeviceName);
        Assert.Equal("Roku · Asked to sign in 2 minutes ago", link.Asked);
        Assert.Equal("The code expires in 8 minutes.", link.Expires);
        Assert.NotNull(link.Warning);
        Assert.Equal("The TV will show admin@example.test. PINs still apply.", link.Shows);
        await link.LinkCommand.ExecuteAsync(null);

        Assert.Equal(LinkTvStep.Done, link.Step);
        Assert.Equal("TV linked", link.DoneTitle);
        Assert.Equal("Living Room Roku will sign in to admin@example.test.", link.DoneDetail);
    }

    [Theory]
    [InlineData(403, null, LinkTvStep.NeedsAdult)]
    [InlineData(404, "That code is unknown, has expired or was already used. Check the code on the TV or ask it for a new one.", LinkTvStep.Entering)]
    [InlineData(429, "Too many tries. Wait a few minutes and try again.", LinkTvStep.Entering)]
    public async Task ACodeTheServerCannotAnswerForSaysWhy(int status, string? error, LinkTvStep step)
    {
        var (_, server, settings) = await Settings();
        server.On("GET", "/link/7KQ4-MNP2", _ => FakeServer.Answer(status, """{"code":"x","message":"No."}"""));
        var link = settings.CreateLinkTv();
        link.Code = "7KQ4-MNP2";

        await Kit.Until(() => link.Step == step && link.Error == error && !link.IsBusy);
        Assert.Single(server.Sent("GET", "/link/7KQ4-MNP2"));
    }

    [Fact]
    public async Task FriendsAndHouseholdCountWhatWaitsOnTheAdultAgainOnAHouseholdEvent()
    {
        var (session, server, settings) = await Settings();
        Assert.Equal((null, "Friends", null, "Household"), (settings.FriendsBadge, settings.FriendsLabel, settings.HouseholdBadge, settings.HouseholdLabel));

        server.Json("GET", "/friend-requests", """
            {"incoming":[{"id":"01a2cbfa-4444-7000-8000-000000000001","fromName":"Sam","createdAt":"2026-12-30T12:00:00Z","expiresAt":"2027-01-29T12:00:00Z"},
                         {"id":"01a2cbfa-4444-7000-8000-000000000002","fromName":"Bo","createdAt":"2026-12-30T12:00:00Z","expiresAt":"2027-01-29T12:00:00Z"},
                         {"id":"01a2cbfa-4444-7000-8000-000000000003","createdAt":"2026-12-30T12:00:00Z","expiresAt":"2027-01-29T12:00:00Z"}],
             "outgoing":[{"id":"01a2cbfa-4444-7000-8000-000000000004","email":"robin@example.test","createdAt":"2026-12-01T12:00:00Z","expiresAt":"2026-12-31T12:00:00Z"}]}
            """);
        server.Json("GET", "/household/offers", """
            {"incoming":[{"id":"01a2cbfa-1111-7000-8000-000000000001","profileId":"01a2cbfa-2222-7000-8000-000000000001","profileName":"Ada","profileKind":"kid",
              "fromName":"Sam","createdAt":"2026-12-30T12:00:00Z","expiresAt":"2027-01-29T12:00:00Z"}],"outgoing":[]}
            """);
        session.SignedIn!.Live.Dispatch(new Event { Kind = EventKind.Household });

        await Kit.Until(() => settings.FriendsBadge is not null && settings.HouseholdBadge is not null);
        Assert.Equal(("2", "Friends, 2 waiting", "1", "Household, 1 waiting"), (settings.FriendsBadge, settings.FriendsLabel, settings.HouseholdBadge, settings.HouseholdLabel));

        server.On("GET", "/friend-requests", _ => FakeServer.Refusal(500, "internal", "Down."));
        server.Json("GET", "/household/offers", """{"incoming":[],"outgoing":[]}""");
        await settings.ReloadAsync();
        Assert.Equal(("2", null, "Household"), (settings.FriendsBadge, settings.HouseholdBadge, settings.HouseholdLabel));
        Assert.Null(settings.Error);
    }

    [Fact]
    public async Task OnlyWhatTheAdultAnswersIsCountedAndNothingOnTheXbox()
    {
        var (_, visitorServer, visitor) = await Settings(profile: "Robin", me: me => me["profiles"]!.AsArray().Add(new JsonObject
        {
            ["id"] = "01a2cbfa-3333-7000-8000-000000000001",
            ["name"] = "Robin",
            ["kind"] = "adult",
            ["present"] = true,
        }));
        Assert.Single(visitorServer.Sent("GET", "/friend-requests"));
        Assert.Empty(visitorServer.Sent("GET", "/household/offers"));

        foreach (var (kid, client) in new[] { (true, Kit.Windows), (false, Kit.Xbox) })
        {
            var (_, server, settings) = await Settings(kid: kid, client: client);
            Assert.Empty(server.Sent("GET", "/friend-requests"));
            Assert.Empty(server.Sent("GET", "/household/offers"));
            Assert.Null(settings.FriendsBadge);
        }
    }

    [Fact]
    public async Task AProfilesOwnValuesAreKeptApart()
    {
        var (session, _, _) = await Settings();
        var values = new ProfileValues(session.SignedIn!);
        values.Set("sort", "title");
        Assert.Equal("title", values.Get("sort"));
        Assert.Null(session.Store.Get("sort"));
        values.Set("sort", null);
        Assert.Null(values.Get("sort"));
    }

    /// <summary>Answers each save with the adult's profile as it now stands, as the server does.</summary>
    internal static void Echo(FakeServer server)
    {
        var profile = JsonNode.Parse(Kit.Me())!["profiles"]![0]!.AsObject();
        server.On("PUT", "/profiles/{id}/preferences", sent =>
        {
            lock (profile)
            {
                foreach (var (key, value) in JsonNode.Parse(sent.Body!)!.AsObject()) profile[key] = value?.DeepClone();
                return FakeServer.Answer(200, profile.ToJsonString());
            }
        });
    }

    [Theory]
    [InlineData(0.5, "a moment ago")]
    [InlineData(1, "1 minute ago")]
    [InlineData(59, "59 minutes ago")]
    [InlineData(150, "2 hours ago")]
    public void HowLongAgoATvAsked(double minutes, string said) => Assert.Equal(said, LinkTvViewModel.Ago(TimeSpan.FromMinutes(minutes)));

    [Fact]
    public void PlatformsAreNamedAsTheServersPagesNameThem()
    {
        Assert.Equal("Apple TV", LinkTvViewModel.PlatformName(Platform.Tvos));
        Assert.Equal("Device", LinkTvViewModel.PlatformName(null));
    }
}
