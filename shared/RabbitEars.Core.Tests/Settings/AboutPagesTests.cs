using System.Globalization;
using System.Text;
using System.Text.Json;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;

namespace RabbitEars.Core.Tests.Settings;

/// <summary>Settings' Credits, Troubleshooting and What's new.</summary>
public class AboutPagesTests
{
    [Fact]
    public async Task CreditsListTheServersSourcesWithTheirHosts()
    {
        var (session, server, _) = await SettingsTests.Settings();
        server.Json("GET", "/credits", """
            {"sources":[{"name":"TMDB","notice":"This product uses the TMDB API.","url":"https://www.themoviedb.org/"},
                        {"name":"Odd","notice":"Odd notice.","url":"not a link"}],"extensions":[]}
            """);
        var credits = (CreditsViewModel)Screens.Create(new CreditsRoute(), session);
        await credits.AppearAsync();

        Assert.Equal(
            [new CreditRow("TMDB", "This product uses the TMDB API.", new Uri("https://www.themoviedb.org/"), "themoviedb.org"), new CreditRow("Odd", "Odd notice.", null, "not a link")],
            credits.Sources);
    }

    [Fact]
    public async Task TroubleshootingNamesThisDeviceAndItsRecentErrorsNewestFirst()
    {
        var (session, server, _) = await SettingsTests.Settings();
        server.On("POST", "/client-errors", _ => FakeServer.Answer(204));
        for (var i = 1; i <= 12; i++) session.Reporter.Report("home", $"Failure {i}");
        await session.Sync!.Started;
        var troubleshooting = (TroubleshootingViewModel)Screens.Create(new TroubleshootingRoute(), session);
        await troubleshooting.AppearAsync();

        Assert.Equal(
            ["App", "Server", "Server address", "Server version", "Built for API", "Sync schema", "Last sync", "Device", "Household", "Profile", "Offline changes", "Network"],
            troubleshooting.Rows.Select(r => r.Label));
        Assert.Equal("This app 1 · server 1", troubleshooting.Rows[5].Value);
        Assert.Matches(@"^\d{1,2}/\d{1,2}/\d{4}, \d{1,2}:\d{2}:\d{2} [AP]M · Sync(ed|ing)$", troubleshooting.Rows[6].Value);
        Assert.Equal("Laptop · 01a2cfb3-64e6-7eda-84ff-29dedb80fd78", troubleshooting.Rows[7].Value);
        Assert.Equal(["admin@example.test", "admin@example.test", "0", "Away"], troubleshooting.Rows.Skip(8).Select(r => r.Value));
        Assert.Equal(10, troubleshooting.Errors.Count);
        Assert.EndsWith(" home: Failure 12", troubleshooting.Errors[0]);
        Assert.EndsWith(" home: Failure 3", troubleshooting.Errors[9]);
        Assert.Matches(@"^\d{1,2}/\d{1,2}/\d{4}, \d{1,2}:\d{2}:\d{2} [AP]M ", troubleshooting.Errors[0]);
        Assert.Equal(string.Join("\n", troubleshooting.Errors), troubleshooting.ErrorLines);
        Assert.StartsWith("Rabbit Ears troubleshooting\nApp: 0.1.0\nServer: ", troubleshooting.Text);
        Assert.Contains("\n\nRecent errors\n", troubleshooting.Text);
    }

    [Fact]
    public async Task TroubleshootingSaysALastSyncTheReplicaNeverRecordedIsUnknown()
    {
        var (session, _, _) = await SettingsTests.Settings();
        await session.Sync!.Started;
        await session.Sync.Replica.WriteAsync(db => (db.Execute("UPDATE sync_state SET synced_at = NULL"), ReplicaChanges.None));
        var troubleshooting = (TroubleshootingViewModel)Screens.Create(new TroubleshootingRoute(), session);

        await troubleshooting.AppearAsync();

        Assert.Matches("^Unknown · Sync(ed|ing)$", troubleshooting.Rows.Single(r => r.Label == "Last sync").Value);
    }

    [Fact]
    public async Task TroubleshootingIsSentAsOneReportCutToWhatTheServerKeeps()
    {
        var (session, server, _) = await SettingsTests.Settings();
        server.On("POST", "/client-errors", _ => FakeServer.Answer(204));
        for (var i = 1; i <= 10; i++) session.Reporter.Report("home", new string('x', 500) + i);
        var troubleshooting = (TroubleshootingViewModel)Screens.Create(new TroubleshootingRoute(), session);
        await troubleshooting.AppearAsync();

        await troubleshooting.SendCommand.ExecuteAsync(null);
        Assert.Equal(TroubleshootingViewModel.Sent, troubleshooting.Status);
        var report = server.Sent("POST", "/client-errors").Select(s => s.Json.GetProperty("entries")[0])
            .Single(e => e.TryGetProperty("level", out var level) && level.GetString() == "troubleshooting");
        Assert.Equal("Troubleshooting details", report.GetProperty("message").GetString());
        Assert.Equal("troubleshooting", report.GetProperty("context").GetString());
        Assert.Equal(troubleshooting.Text[..4000], report.GetProperty("detail").GetString());

        server.On("POST", "/client-errors", _ => FakeServer.Refusal(403, "forbidden", "Not allowed."));
        await troubleshooting.SendCommand.ExecuteAsync(null);
        Assert.Equal("Not allowed.", troubleshooting.Status);
        troubleshooting.DidCopy();
        Assert.Equal(TroubleshootingViewModel.Copied, troubleshooting.Status);
    }

    [Fact]
    public async Task TroubleshootingSummarizesThePlaybackCapabilitiesAndSendsThemWhole()
    {
        var (session, server, _) = await SettingsTests.Settings();
        server.On("POST", "/client-errors", _ => FakeServer.Answer(204));
        session.Reporter.Report("home", "Failure");
        var troubleshooting = (TroubleshootingViewModel)Screens.Create(new TroubleshootingRoute(), session);
        troubleshooting.Attach(new DeviceFacts(ClientName.Windows, 3840, 2160, 59.94, Hdr: true, AudioChannels: 6),
            () => Task.FromResult(new DecoderSupport(Hevc: true, Ac3: false, Eac3: false, Opus: false, Flac: false)));
        await troubleshooting.AppearAsync();

        Assert.Equal(
            [("Video", "H.264 up to 3840×2160, HEVC up to 3840×2160"), ("HDR", "hdr10"), ("Display", "3840×2160, 60 Hz, HDR"), ("Audio", "6 channels")],
            troubleshooting.Rows.Skip(12).Select(r => (r.Label, r.Value)));
        Assert.DoesNotContain("Capabilities", troubleshooting.Text);

        await troubleshooting.SendCommand.ExecuteAsync(null);
        var detail = server.Sent("POST", "/client-errors").Select(s => s.Json.GetProperty("entries")[0])
            .Single(e => e.TryGetProperty("level", out var level) && level.GetString() == "troubleshooting").GetProperty("detail").GetString()!;
        var parts = detail.Split("\n\nCapabilities\n");
        Assert.Equal(troubleshooting.Text.Split("\n\n")[0], parts[0]);
        var json = parts[1].Split("\n\nRecent errors\n");
        using var capabilities = JsonDocument.Parse(json[0]);
        Assert.Equal(3840, capabilities.RootElement.GetProperty("display").GetProperty("width").GetInt32());
        Assert.Equal(2, capabilities.RootElement.GetProperty("decoder").GetProperty("videoCodecs").GetArrayLength());
        Assert.EndsWith(" home: Failure", json[1]);
    }

    [Fact]
    public async Task TheSentReportIsCutToWhatTheServerKeepsWithTheCapabilities()
    {
        var (session, server, _) = await SettingsTests.Settings();
        server.On("POST", "/client-errors", _ => FakeServer.Answer(204));
        for (var i = 1; i <= 10; i++) session.Reporter.Report("home", new string('x', 500) + i);
        var troubleshooting = (TroubleshootingViewModel)Screens.Create(new TroubleshootingRoute(), session);
        troubleshooting.Attach(new DeviceFacts(ClientName.Windows, 1920, 1080), () => Task.FromResult(new DecoderSupport(false, false, false, false, false)));
        await troubleshooting.AppearAsync();
        await troubleshooting.SendCommand.ExecuteAsync(null);
        var detail = server.Sent("POST", "/client-errors").Select(s => s.Json.GetProperty("entries")[0])
            .Single(e => e.TryGetProperty("level", out var level) && level.GetString() == "troubleshooting").GetProperty("detail").GetString()!;
        Assert.Equal(4000, detail.Length);
        Assert.Contains("\n\nCapabilities\n{", detail);
    }

    public static TheoryData<ClientName, string> Changelogs => new() { { ClientName.Windows, "changelog-windows.json" }, { ClientName.Xbox, "changelog-xbox.json" } };

    [Theory]
    [MemberData(nameof(Changelogs))]
    public void WhatsNewIsTheAppsOwnChangelogNewestFirst(ClientName name, string file)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Repository", file)));
        var whatsNew = new WhatsNewViewModel(new ClientInfo(name, "1.2.3", "Test"));

        Assert.False(whatsNew.IsEmpty);
        Assert.Equal(
            json.RootElement.EnumerateArray().Select(e => e.GetProperty("changes").EnumerateArray().Select(c => c.GetString()!).ToList()),
            whatsNew.Days.Select(d => d.Changes.ToList()));
        var first = DateOnly.ParseExact(json.RootElement[0].GetProperty("date").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Equal(first.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture), whatsNew.Days[0].Date);
        Assert.Equal([true, .. Enumerable.Repeat(false, whatsNew.Days.Count - 1)], whatsNew.Days.Select(d => d.Newest));
        Assert.Equal(string.Join("\n", whatsNew.Days[0].Changes.Select(c => "\u2022 " + c)), whatsNew.Days[0].Lines);
    }

    [Theory]
    [InlineData("""[{"date":"2026-12-05","changes":["One."]},{"date":"2026-12-06","changes":["Two."]}]""")]
    [InlineData("""[{"date":"2026-12-5","changes":["One."]}]""")]
    [InlineData("""[{"date":"2026-02-30","changes":["One."]}]""")]
    [InlineData("""[{"date":"2026-12-05","changes":[]}]""")]
    [InlineData("""[{"date":"2026-12-05","changes":[""]}]""")]
    [InlineData("""{"date":"2026-12-05"}""")]
    [InlineData("not json")]
    public void AMalformedChangelogReadsAsEmpty(string json) =>
        Assert.Empty(WhatsNewViewModel.Read(new MemoryStream(Encoding.UTF8.GetBytes(json))));

    [Fact]
    public void AChangelogDayIsItsLongFormInEveryTimeZone() =>
        Assert.Equal(
            [new ChangelogDay("December 5, 2026", ["One.", "Two."], true), new ChangelogDay("November 30, 2026", ["Three."], false)],
            WhatsNewViewModel.Read(new MemoryStream("""[{"date":"2026-12-05","changes":["One.","Two."]},{"date":"2026-11-30","changes":["Three."]}]"""u8.ToArray()))
                .Select(d => d with { Changes = [.. d.Changes] }),
            (a, b) => a.Date == b.Date && a.Newest == b.Newest && a.Changes.SequenceEqual(b.Changes));

    [Fact]
    public async Task EachSettingsPageHasItsScreen()
    {
        var (session, _, _) = await SettingsTests.Settings();
        Assert.IsType<HouseholdSettingsViewModel>(Screens.Create(new HouseholdSettingsRoute(), session));
        Assert.IsType<FriendsViewModel>(Screens.Create(new FriendsRoute(), session));
        Assert.IsType<CreditsViewModel>(Screens.Create(new CreditsRoute(), session));
        Assert.IsType<TroubleshootingViewModel>(Screens.Create(new TroubleshootingRoute(), session));
        Assert.IsType<WhatsNewViewModel>(Screens.Create(new WhatsNewRoute(), session));
    }
}
