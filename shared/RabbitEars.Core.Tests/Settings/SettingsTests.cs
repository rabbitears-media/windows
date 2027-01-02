using System.Text.Json;
using System.Text.Json.Nodes;
using RabbitEars.Api.Models;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using RabbitEars.Core.Tests.Sync;

namespace RabbitEars.Core.Tests.Settings;

public class SettingsTests
{
    public static TheoryData<string> Sets => [.. Contract.Sets];

    /// <summary>Settings for the adult browsing, over the set's server answering Me as changed.</summary>
    internal static async Task<(AppSession Session, FakeServer Server, SettingsViewModel Settings)> Settings(
        string set = "current", Action<JsonObject>? me = null, bool kid = false, ClientInfo? client = null, string? profile = null, TimeProvider? time = null,
        Network? network = null)
    {
        var server = Kit.Server(set).Json("GET", "/me", Kit.Me(set, me));
        var session = Kit.Session((network ?? new Network()).Serve(Kit.Https, server), Kit.SignedInStore(), client, time);
        await session.LaunchAsync(Kit.Cancel);
        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Name == (profile ?? (kid ? "Kit" : "admin@example.test"))));
        await session.SignedIn!.Sync.Started;
        var settings = new SettingsViewModel(session);
        await settings.AppearAsync();
        return (session, server, settings);
    }

    /// <summary>The actions the queue has sent, waiting out the pause before a flush (by moving a manual clock on).</summary>
    internal static async Task<List<JsonElement>> SentActions(FakeServer server, int count, ManualTime? time = null)
    {
        List<JsonElement> Sent() => [.. server.Sent("POST", "/sync/actions").SelectMany(s => s.Json.GetProperty("actions").EnumerateArray())];
        await Kit.Until(() =>
        {
            time?.Advance(TimeSpan.FromSeconds(2));
            return Sent().Count >= count;
        });
        return Sent();
    }

    [Fact]
    public async Task ShowSubtitlesIsOfferedAsAlwaysForForeignSpeechOrNeverAndSavedAsTheModeItNames()
    {
        var (session, server, settings) = await Settings("current");
        Assert.True(settings.OffersSubtitleMode);
        Assert.Equal(["Always", "For foreign speech", "Never"], SettingsViewModel.SubtitleModes.Select(c => c.Label));
        Assert.Equal(SubtitleMode.Foreign, settings.SubtitleMode);

        settings.SubtitleMode = SubtitleMode.Never;

        await Kit.Until(() => session.SignedIn!.Profile.SubtitleMode == SubtitleMode.Never);
        var action = Assert.Single(await SentActions(server, 1));
        Assert.Equal("""{"subtitleMode":"never"}""", action.GetProperty("body").GetRawText());
    }

    [Fact]
    public async Task AServerBeforeTheSubtitleModeOffersNoShowSubtitlesAndKeepsTheDefault()
    {
        var (_, _, settings) = await Settings("0.60.0");

        Assert.False(settings.OffersSubtitleMode);
        Assert.Equal(SubtitleMode.Foreign, settings.SubtitleMode);
    }

    [Theory]
    [MemberData(nameof(Sets))]
    public async Task AChangeIsMadeInTheReplicaAtOnceQueuedAloneAndShownInMe(string set)
    {
        var (session, server, settings) = await Settings(set);
        Assert.True(settings.Autoplay);
        settings.Autoplay = false;

        await Kit.Until(() => session.SignedIn!.Profile.Autoplay == false);
        Assert.Equal(1L, await session.SignedIn!.Sync.Replica.ReadAsync(db => db.Long("SELECT no_autoplay FROM account WHERE id = ?1", Kit.ActiveId(set))));
        var action = Assert.Single(await SentActions(server, 1));
        Assert.Equal(("setProfilePreferences", "PUT", $"/profiles/{Kit.ActiveId(set)}/preferences"),
            (action.GetProperty("operationId").GetString(), action.GetProperty("method").GetString(), action.GetProperty("path").GetString()));
        Assert.Equal("""{"autoplay":false}""", action.GetProperty("body").GetRawText());
        Assert.Equal([("account", Kit.ActiveId(set).ToString())], action.GetProperty("touched").EnumerateArray().Select(t => (t.GetProperty("table").GetString()!, t.GetProperty("key")[0].GetString()!)));
        Assert.Empty(server.Sent("PUT", "/profiles/{id}/preferences"));
        Assert.False(settings.Autoplay);
    }

    [Fact]
    public async Task AChangeIsMadeWithTheServerUnreachableAndStaysQueued()
    {
        var network = new Network();
        var (session, _, settings) = await Settings(network: network);
        network.Drop(Kit.Https);

        settings.SkipForwardSeconds = 30;
        settings.AudioLanguage = "fre";

        await Kit.Until(() => session.SignedIn!.Profile is { SkipForwardSeconds: 30, AudioLanguage: "fre" });
        Assert.Equal((30, "fre"), (settings.SkipForwardSeconds, settings.AudioLanguage));
        Assert.Null(settings.SaveError);
        var queued = SyncKit.Queued(session.SignedIn!.Sync.Replica.Folder);
        Assert.Equal(["""{"skipForwardSeconds":30}""", """{"audioLanguage":"fre"}"""], queued.Select(q => q.Body));
    }

    [Fact]
    public async Task AChangeBeforeTheFirstSnapshotIsRefusedAndPutBack()
    {
        var server = Kit.Server("current").Json("GET", "/me", Kit.Me("current")).On("GET", "/sync/snapshot", _ => FakeServer.Answer(503));
        var session = Kit.Session(new Network().Serve(Kit.Https, server), Kit.SignedInStore());
        await session.LaunchAsync(Kit.Cancel);
        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Name == "admin@example.test"));
        await session.SignedIn!.Sync.Started;
        Assert.True(session.SignedIn.Sync.Replica.IsEmpty);
        var settings = new SettingsViewModel(session);
        await settings.AppearAsync();

        settings.Autoplay = false;

        await Kit.Until(() => settings.SaveError is not null && settings.Autoplay);
        Assert.Equal("Something went wrong. Try again.", settings.SaveError);
        Assert.Empty(server.Sent("PUT", "/profiles/{id}/preferences"));
        Assert.Empty(SyncKit.Queued(session.SignedIn.Sync.Replica.Folder));
    }

    [Fact]
    public async Task AChangeTheServerRefusesIsSaidAsProfileSettings()
    {
        var (session, server, settings) = await Settings();
        server.On("POST", "/sync/actions", sent => FakeServer.Answer(200, $$"""{"results":[{"id":"{{sent.Json.GetProperty("actions")[0].GetProperty("id").GetString()}}","result":"rejected","code":"forbidden"}]}"""));
        var said = new List<string>();
        session.SignedIn!.Sync.Said += said.Add;

        settings.SkipForwardSeconds = 30;

        await Kit.Until(() => said.Count == 1);
        Assert.Equal("Couldn’t save profile settings.", said[0]);
    }

    [Fact]
    public async Task ASettingChangedOnAnotherDeviceShowsOnceTheReplicaHearsOfIt()
    {
        var (session, server, settings) = await Settings();
        var replica = session.SignedIn!.Sync.Replica;
        var reads = server.Sent("GET", "/me").Count;

        // A commit that names no row of the household's tables is not heard by Settings; the next that names one is.
        await FriendRowsTests.Commit(replica, db => db.Execute("UPDATE account SET no_autoplay = 1, skip_back_seconds = 60 WHERE id = ?1", SyncKit.Admin), ("watch_state", [SyncKit.Admin, SyncKit.Watched]));
        await FriendRowsTests.Commit(replica, _ => { }, ("account", [SyncKit.Admin]));

        await Kit.Until(() => settings is { Autoplay: false, SkipBackSeconds: 60 });
        Assert.Equal(reads + 1, server.Sent("GET", "/me").Count);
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
    public async Task WhatIsOfferedFollowsTheServerAndTheProfile()
    {
        var (_, _, adult) = await Settings();
        Assert.True(adult.IsAdult);
        Assert.False(adult.ShowsSegments);
        Assert.False(adult.OffersGravatar);
        Assert.True(adult.ShowsColors);
        Assert.True(adult.OffersChangePassword);
        Assert.True(adult.OffersLinkTv);
        Assert.Equal("This device", adult.DeviceTitle);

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
    public async Task HomeRowsMoveAndSwitchEachQueuedWholeAndARowThisBuildDoesNotKnowIsLeftOutOfThem()
    {
        var (session, server, settings) = await Settings();
        Assert.Equal(["Next up", "On now", "Occasions", "Recently added", "New from your channels"], settings.HomeRows.Select(r => r.Label));
        settings.MoveHomeRowDownCommand.Execute(settings.HomeRows[0]);
        settings.ToggleHomeRowCommand.Execute(settings.HomeRows[4]);

        var actions = await SentActions(server, 2);
        Assert.Equal(
            """{"homeRows":[{"enabled":true,"kind":"on_now"},{"enabled":true,"kind":"next_up"},{"enabled":true,"kind":"occasion"},{"enabled":true,"kind":"recently_added"},{"enabled":false,"kind":"new_videos"}]}""",
            actions[1].GetProperty("body").GetRawText());
        Assert.Equal(["account", "home_row", "home_row", "home_row", "home_row", "home_row"], actions[1].GetProperty("touched").EnumerateArray().Select(t => t.GetProperty("table").GetString()));
        Assert.Equal(["On now", "Next up", "Occasions", "Recently added", "New from your channels"], settings.HomeRows.Select(r => r.Label));
        Assert.Equal(("on_now", 0L, 1L), await session.SignedIn!.Sync.Replica.ReadAsync(db => db.Rows("SELECT kind, position, enabled FROM home_row WHERE account_id = ?1 ORDER BY position",
            r => (r.GetString(0), r.GetInt64(1), r.GetInt64(2)), SyncKit.Admin).First()));
    }

    [Fact]
    public async Task ARowThisBuildDoesNotKnowRefusesTheSaveWhileTheReplicaLacksTheProfile()
    {
        var (session, server, settings) = await Settings(me: me => me["profiles"]![0]!["homeRows"]!.AsArray().Add(new JsonObject { ["kind"] = "someday", ["enabled"] = true }));
        await FriendRowsTests.Commit(session.SignedIn!.Sync.Replica, db => db.Execute("DELETE FROM account WHERE id = ?1", SyncKit.Admin));
        await session.RereadAsync();

        Assert.Equal(5, settings.HomeRows.Count);
        settings.ToggleHomeRowCommand.Execute(settings.HomeRows[0]);
        Assert.Equal(SettingsViewModel.UnknownHomeRows, settings.SaveError);
        var shown = settings.HomeRows.ToList();
        settings.HomeRows.Move(0, 1);
        settings.SaveHomeRowOrderCommand.Execute(null);
        Assert.Equal(shown, settings.HomeRows);
        Assert.Empty(server.Sent("POST", "/sync/actions"));
    }

    [Fact]
    public async Task HomeRowsADragHasMovedAreSavedInTheirNewOrder()
    {
        var (_, server, settings) = await Settings();
        settings.HomeRows.Move(0, 2);
        settings.SaveHomeRowOrderCommand.Execute(null);

        Assert.Equal(
            """{"homeRows":[{"enabled":true,"kind":"on_now"},{"enabled":true,"kind":"occasion"},{"enabled":true,"kind":"next_up"},{"enabled":true,"kind":"recently_added"},{"enabled":true,"kind":"new_videos"}]}""",
            Assert.Single(await SentActions(server, 1)).GetProperty("body").GetRawText());
    }

    private static string Listed(SettingsViewModel settings) => string.Join(" | ", settings.Sections.Select(g => string.Join(", ", g.Select(settings.SectionTitle))));

    [Fact]
    public async Task TheSectionsAreGroupedAsMacOsListsThemForTheProfileAndThisDevice()
    {
        var (_, _, adult) = await Settings();
        Assert.Equal("Browsing, Playback | Account, Friends, Household, This device | Credits, Troubleshooting, What’s new", Listed(adult));
        var (_, _, kid) = await Settings(kid: true);
        Assert.Equal("Browsing, Playback | Account | Credits, Troubleshooting, What’s new", Listed(kid));

        // Where this PC downloads, for an adult of a Me without a household.
        async Task<string> Downloading(string profile)
        {
            var server = Kit.Server("current").Json("GET", "/me", Kit.Me("current", me => me.Remove("household")));
            var store = Kit.SignedInStore();
            using var scratch = new Scratch();
            var session = new AppSession(Kit.Windows, store, Kit.Replicas(store), new Network().Serve(Kit.Https, server))
            {
                Probe = (_, _, _) => Task.FromException<string>(new IOException("No handshake.")),
                Downloads = new DownloadStore(Path.Combine(scratch.Folder, "Downloads")),
            };
            await session.LaunchAsync(Kit.Cancel);
            await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Name == profile));
            return Listed(new SettingsViewModel(session));
        }
        Assert.Equal("Browsing, Downloads, Playback | Account, Friends, This device | Credits, Troubleshooting, What’s new", await Downloading("admin@example.test"));
        Assert.Equal("Browsing, Playback | Account | Credits, Troubleshooting, What’s new", await Downloading("Kit"));
    }

    [Fact]
    public async Task ASectionWithAPageOfItsOwnHasItsScreenUntilAnotherIsShownAndIsHiddenWithSettings()
    {
        var (_, _, settings) = await Settings();
        Assert.Equal((SettingsSection.Browsing, null, null), (settings.Pane, settings.PaneRoute, settings.PaneScreen));

        settings.Pane = SettingsSection.Troubleshooting;
        Assert.Equal(new TroubleshootingRoute(), settings.PaneRoute);
        var troubleshooting = Assert.IsType<TroubleshootingViewModel>(settings.PaneScreen);
        await troubleshooting.AppearAsync();
        settings.Disappear();
        Assert.False(troubleshooting.IsShown);

        settings.Pane = SettingsSection.Household;
        Assert.IsType<HouseholdSettingsViewModel>(settings.PaneScreen);
        settings.Pane = SettingsSection.Playback;
        Assert.Equal((null, null), (settings.PaneRoute, settings.PaneScreen));
    }

    [Fact]
    public async Task ASectionNoLongerListedGivesWayToBrowsing()
    {
        var (session, server, settings) = await Settings();
        settings.Pane = SettingsSection.Household;

        server.Json("GET", "/me", Kit.Me("current", me => me.Remove("household")));
        await session.RereadAsync();

        Assert.DoesNotContain(SettingsSection.Household, settings.Sections.SelectMany(g => g));
        Assert.Equal((SettingsSection.Browsing, null), (settings.Pane, settings.PaneScreen));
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
        Assert.Equal("""{"audioLanguage":"fre"}""", (await SentActions(server, 1))[0].GetProperty("body").GetRawText());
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
        var (session, _, _) = await Settings();
        Assert.Equal(
            [new("App", "0.1.0"), new("Server", "Test"), new("Server address", "media.example.com"), new("Server version", "0.65.0"), new AboutRow("Built for API", "0.65.0")],
            SettingsViewModel.AboutRows(session, session.SignedIn!.Server.Endpoint));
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

        Assert.Equal("0.62.0", SettingsViewModel.AboutRows(later, later.SignedIn!.Server.Endpoint).Single(r => r.Label == "Server version").Value);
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
    public async Task FriendsAndHouseholdCountWhatWaitsOnTheAdultFromTheReplicaAndAgainOnAHouseholdChange()
    {
        var (session, server, settings) = await Settings();
        Assert.Equal((null, "Friends", null, "Household"), (settings.FriendsBadge, settings.FriendsLabel, settings.HouseholdBadge, settings.HouseholdLabel));
        var replica = session.SignedIn!.Sync.Replica;
        var (first, second, third, offer) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());

        await FriendRowsTests.Commit(replica, db =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            FriendRowsTests.Person(db, FriendRowsTests.Ada, "Ada");
            FriendRowsTests.Person(db, FriendRowsTests.Fay, "Fay", kind: "kid");
            foreach (var id in new[] { first, second })
                db.Execute("INSERT INTO friend_request_in (id, from_id, to_id, created_at, expires_at) VALUES (?1, ?2, ?3, ?4, ?5)", id, FriendRowsTests.Ada, SyncKit.Admin, now, now + 86_400_000);
            db.Execute("INSERT INTO friend_request_in (id, from_id, to_id, created_at, expires_at) VALUES (?1, ?2, ?3, ?4, ?5)", third, FriendRowsTests.Ada, SyncKit.Admin, now, now - 1);
            db.Execute("INSERT INTO profile_offer_in (id, profile_id, from_id, to_id, created_at, expires_at) VALUES (?1, ?2, ?3, ?4, ?5, ?6)", offer, FriendRowsTests.Fay, FriendRowsTests.Ada, SyncKit.Admin, now, now + 86_400_000);
        }, ("friend_request_in", [first]), ("profile_offer_in", [offer]));

        await Kit.Until(() => settings.FriendsBadge is not null && settings.HouseholdBadge is not null);
        Assert.Equal(("2", "Friends, 2 waiting", "1", "Household, 1 waiting"), (settings.FriendsBadge, settings.FriendsLabel, settings.HouseholdBadge, settings.HouseholdLabel));
        Assert.Empty(server.Sent("GET", "/friend-requests"));
        Assert.Empty(server.Sent("GET", "/household/offers"));

        await FriendRowsTests.Commit(replica, db => db.Execute("DELETE FROM friend_request_in WHERE id = ?1", first), ("friend_request_in", [first]));
        await Kit.Until(() => settings.FriendsBadge == "1");
    }

    [Fact]
    public async Task OnlyWhatTheAdultAnswersIsCountedAndNothingOnTheXbox()
    {
        var request = Guid.CreateVersion7();
        var robin = Guid.Parse("01a2cbfa-3333-7000-8000-000000000001");
        var (visitorSession, _, visitor) = await Settings(profile: "Robin", time: new ManualTime(), me: me =>
        {
            me["profiles"]!.AsArray().Add(new JsonObject { ["id"] = robin.ToString(), ["name"] = "Robin", ["kind"] = "adult", ["present"] = true });
            me["activeProfileId"] = robin.ToString();
        });
        await FriendRowsTests.Commit(visitorSession.SignedIn!.Sync.Replica, db =>
        {
            FriendRowsTests.Person(db, FriendRowsTests.Ada, "Ada", seen: false);
            db.Execute("INSERT INTO account_visible (profile_id, account_id) VALUES (?1, ?2)", robin, FriendRowsTests.Ada);
            db.Execute("INSERT INTO friend_request_in (id, from_id, to_id, created_at, expires_at) VALUES (?1, ?2, ?3, ?4, ?5)", request, FriendRowsTests.Ada, robin, FriendRowsTests.Ms(0), FriendRowsTests.Ms(30));
            db.Execute("INSERT INTO profile_offer_in (id, profile_id, from_id, to_id, created_at, expires_at) VALUES (?1, ?2, ?2, ?3, ?4, ?5)", request, FriendRowsTests.Ada, robin, FriendRowsTests.Ms(0), FriendRowsTests.Ms(30));
        }, ("friend_request_in", [request]));
        await visitor.ReloadAsync();
        Assert.Equal("1", visitor.FriendsBadge);
        Assert.Null(visitor.HouseholdBadge);

        foreach (var (kid, client) in new[] { (true, Kit.Windows), (false, Kit.Xbox) })
        {
            var (session, _, settings) = await Settings(kid: kid, client: client);
            await FriendRowsTests.Commit(session.SignedIn!.Sync.Replica, db =>
            {
                FriendRowsTests.Person(db, FriendRowsTests.Ada, "Ada");
                FriendRowsTests.Request(db, Guid.CreateVersion7(), FriendRowsTests.Ada, 0, 30);
            }, ("friend_request_in", [request]));
            await settings.ReloadAsync();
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
