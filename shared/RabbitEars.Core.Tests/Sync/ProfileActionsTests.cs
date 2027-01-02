using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.FriendActionsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>A profile's settings: each change made in the replica as the server makes it, queued as the request that makes it, and laid over Me.</summary>
public class ProfileActionsTests
{
    private static readonly ManualTime Time = new();

    private static ActionQueue Queue(Replica replica) =>
        new(replica, new FakeServer().Connect(), null, null, () => Task.Delay(Timeout.Infinite), Time);

    private static Task<(long Hide, long? Stopped, long? Forward, long? Back, string? Intro, string? Credits, string? Audio, string? Subtitle, long? NoGravatar, string? Color)> Account(Replica replica, Guid id) =>
        replica.ReadAsync(db => db.Rows("""
            SELECT COALESCE(hide_kids_content, 0), no_autoplay, skip_forward_seconds, skip_back_seconds, intro_skip, credits_skip, audio_language, subtitle_language, no_gravatar, color
            FROM account WHERE id = ?1
            """,
            r => (r.GetInt64(0), r.IsDBNull(1) ? (long?)null : r.GetInt64(1), r.IsDBNull(2) ? (long?)null : r.GetInt64(2), r.IsDBNull(3) ? (long?)null : r.GetInt64(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7),
                r.IsDBNull(8) ? (long?)null : r.GetInt64(8), r.IsDBNull(9) ? null : r.GetString(9)), id).Single());

    [Fact]
    public async Task OnlyWhatIsGivenChangesAndTheRequestCarriesOnlyThat()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var queue = Queue(replica);
        var before = await Account(replica, Admin);

        await queue.SetPreferencesAsync(Admin, new ProfilePreferences { Autoplay = false, SkipForwardSeconds = 30, IntroSkip = SkipMode.Auto, HideKidsContent = true }, Admin);

        var after = await Account(replica, Admin);
        Assert.Equal(before with { Hide = 1, Stopped = 1, Forward = 30, Intro = "auto" }, after);
        var (operation, method, path, body) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("setProfilePreferences", "PUT", $"/profiles/{Admin}/preferences"), (operation, method, path));
        Assert.Equal("""{"autoplay":false,"hideKidsContent":true,"introSkip":"auto","skipForwardSeconds":30}""", body);
        Assert.Equal(["account " + Admin], Touched(scratch.Folder));
    }

    [Fact]
    public async Task EachSettingGoesToItsOwnColumnAndAnEmptyLanguageClearsIt()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var queue = Queue(replica);

        await queue.SetPreferencesAsync(Admin, new ProfilePreferences
        {
            Autoplay = true,
            UseGravatar = false,
            SkipBackSeconds = 60,
            CreditsSkip = SkipMode.Off,
            AudioLanguage = "fre",
            SubtitleLanguage = "eng",
        }, Admin);
        Assert.Equal((0L, 1L, 60L, "off", "fre", "eng"), await replica.ReadAsync(db => db.Rows(
            "SELECT no_autoplay, no_gravatar, skip_back_seconds, credits_skip, audio_language, subtitle_language FROM account WHERE id = ?1",
            r => (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.GetString(4), r.GetString(5)), Admin).Single()));

        await queue.SetPreferencesAsync(Admin, new ProfilePreferences { AudioLanguage = "", SubtitleLanguage = "" }, Admin);
        var cleared = await Account(replica, Admin);
        Assert.Equal((null, null, 1L, 60L, "off"), (cleared.Audio, cleared.Subtitle, cleared.NoGravatar, cleared.Back, cleared.Credits));
    }

    [Fact]
    public async Task AColorIsMirroredIntoTheProfilesCardAndTouchesIt()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;

        await Queue(replica).SetPreferencesAsync(Kid, new ProfilePreferences { Color = "#AA3355" }, Admin);

        Assert.Equal("#AA3355", (await Account(replica, Kid)).Color);
        Assert.Equal("#AA3355", await replica.ReadAsync(db => db.Text("SELECT color FROM account_card WHERE id = ?1", Kid)));
        Assert.Equal([$"account {Kid}", $"account_card {Kid}"], Touched(scratch.Folder));
        Assert.Equal($"/profiles/{Kid}/preferences", Assert.Single(Queued(scratch.Folder)).Path);
    }

    [Fact]
    public async Task HomeRowsReplaceTheProfilesNumberedInOrderAndEachTouchesItsRow()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        await Seed(replica, db => db.Execute("INSERT INTO home_row (account_id, kind, position, enabled) VALUES (?1, 'next_up', 0, 1), (?1, 'on_now', 1, 1)", Admin));
        var rows = new List<HomeRowSetting>
        {
            new() { Kind = HomeRowSetting_kind.Recently_added, Enabled = true },
            new() { Kind = HomeRowSetting_kind.Next_up, Enabled = false },
        };

        await Queue(replica).SetPreferencesAsync(Admin, new ProfilePreferences { HomeRows = rows }, Admin);

        Assert.Equal([("recently_added", 0L, 1L), ("next_up", 1L, 0L)], await replica.ReadAsync(db => db.Rows(
            "SELECT kind, position, enabled FROM home_row WHERE account_id = ?1 ORDER BY position", r => (r.GetString(0), r.GetInt64(1), r.GetInt64(2)), Admin)));
        Assert.Equal([$"account {Admin}", $"home_row {Admin} recently_added", $"home_row {Admin} next_up"], Touched(scratch.Folder));
        using var json = JsonDocument.Parse(Assert.Single(Queued(scratch.Folder)).Body!);
        Assert.Equal(["recently_added", "next_up"], json.RootElement.GetProperty("homeRows").EnumerateArray().Select(r => r.GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task TheReplicasSettingsAreLaidOverMeAndAProfileItLacksKeepsTheServers()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var stranger = Guid.CreateVersion7();
        await Seed(replica, db =>
        {
            db.Execute("""
                UPDATE account SET no_autoplay = 1, hide_kids_content = 1, no_gravatar = 1, skip_forward_seconds = 60, skip_back_seconds = NULL, intro_skip = 'off',
                    audio_language = 'fre', subtitle_language = NULL, color = NULL WHERE id = ?1
                """, Admin);
            db.Execute("UPDATE account SET hide_kids_content = 1, no_gravatar = 1, color = '#010203' WHERE id = ?1", Kid);
            db.Execute("INSERT INTO home_row (account_id, kind, position, enabled) VALUES (?1, 'on_now', 0, 0), (?1, 'holograms', 1, 1), (?1, 'next_up', 2, 1)", Admin);
        });
        var me = new Me
        {
            Account = new Account { Id = Admin, Kind = AccountKind.Adult, AvatarUrl = "/picture", SubtitleLanguage = "eng" },
            Profiles =
            [
                new Account { Id = Admin, Kind = AccountKind.Adult, AvatarUrl = "/picture", Autoplay = true, SkipBackSeconds = 20, SubtitleLanguage = "eng" },
                new Account { Id = Kid, Kind = AccountKind.Kid, HideKidsContent = false, UseGravatar = true, AvatarUrl = "/kid" },
                new Account { Id = stranger, Kind = AccountKind.Adult, Autoplay = true, Color = "#FFFFFF" },
            ],
        };

        await ProfileSettings.LayOverAsync(me, replica);

        var admin = me.Profiles![0];
        Assert.Equal((false, true, false, null, 60, 20, SkipMode.Off, "fre", null), (admin.Autoplay, admin.HideKidsContent, admin.UseGravatar, admin.AvatarUrl, admin.SkipForwardSeconds, admin.SkipBackSeconds, admin.IntroSkip, admin.AudioLanguage, admin.SubtitleLanguage));
        Assert.Equal(SessionPalette(Admin), admin.Color);
        Assert.Equal([HomeRowSetting_kind.On_now, HomeRowSetting_kind.Next_up, HomeRowSetting_kind.Occasion, HomeRowSetting_kind.Recently_added, HomeRowSetting_kind.New_videos], admin.HomeRows!.Select(r => r.Kind!.Value));
        Assert.Equal([false, true, true, true, true], admin.HomeRows!.Select(r => r.Enabled == true));
        Assert.Equal(false, me.Account!.Autoplay);
        var kid = me.Profiles[1];
        Assert.Equal((false, "#010203", "/kid"), (kid.HideKidsContent, kid.Color, kid.AvatarUrl));
        Assert.Equal((true, "#FFFFFF"), (me.Profiles[2].Autoplay, me.Profiles[2].Color));
    }

    [Fact]
    public async Task AReplicaWithNothingYetLeavesMeAsTheServerSaidIt()
    {
        using var scratch = new Scratch();
        using var replica = new Replica(scratch.Folder);
        replica.Open();
        var me = new Me { Account = new Account { Id = Admin, Autoplay = false }, Profiles = [new Account { Id = Admin, Autoplay = false }] };

        await ProfileSettings.LayOverAsync(me, replica);

        Assert.False(me.Profiles![0].Autoplay);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSubtitleModeIsSentAndKeptOnlyForAServerThatListsIt(bool listed)
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var queue = new ActionQueue(replica, new FakeServer().Connect(), null, null, () => Task.Delay(Timeout.Infinite), Time, () => new ServerFeatures(listed ? [ServerFeatures.SubtitleMode] : []));

        await queue.SetPreferencesAsync(Admin, new ProfilePreferences { SubtitleMode = SubtitleMode.Never, Autoplay = false }, Admin);

        var (_, _, _, sent) = Assert.Single(Queued(scratch.Folder));
        var body = JsonDocument.Parse(sent!).RootElement;
        Assert.Equal(listed, body.TryGetProperty("subtitleMode", out var mode) && mode.GetString() == "never");
        Assert.False(body.GetProperty("autoplay").GetBoolean());
        Assert.Equal(listed ? "never" : "foreign", await replica.ReadAsync(db => db.Text($"SELECT subtitle_mode FROM {ReplicaPeople.Stored("account")} WHERE id = ?1", Admin)));
    }

    private static string SessionPalette(Guid id) => RabbitEars.Core.Session.SessionText.Color(null, id);
}
