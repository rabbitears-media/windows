using RabbitEars.Core.Settings;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Settings.SettingsLevel;

namespace RabbitEars.Core.Tests.Settings;

public class SettingsLevelsTests
{
    private readonly List<Route> routes = [];

    private async Task<(SettingsViewModel Settings, SettingsLevels Levels)> Open(bool kid = false)
    {
        var (session, server, settings) = await SettingsTests.Settings(kid: kid);
        SettingsTests.Echo(server);
        session.SignedIn!.Navigator.Requested += routes.Add;
        return (settings, new SettingsLevels(settings));
    }

    private static string[] Labels(IEnumerable<SettingsLine> lines) => [.. lines.Select(l => l.Label)];

    [Fact]
    public async Task TheSectionsComeInTheTvClientsOrderAndPreviewTheFocusedSectionsSettings()
    {
        var (settings, levels) = await Open();
        Assert.Equal(["Browsing", "Playback", "Account", "Household", "This PC", "Credits", "Troubleshooting", "What’s new"], Labels(levels.Left));
        Assert.Equal(settings.AppVersion, levels.Left[^1].Value);
        Assert.Equal((Sections, 0, "Settings"), (levels.Level, levels.Focus, levels.Crumbs));
        Assert.Equal(["Hide kids’ content", "Next up", "On now", "Occasions", "Recently added", "New from your channels"], Labels(levels.Right));

        levels.Focused(1);
        Assert.Equal(["Autoplay", "Skip forward", "Skip back", "Audio language", "Subtitle language"], Labels(levels.Right));
        Assert.Equal("10 seconds", levels.Right[1].Value);
        levels.Focused(6);
        Assert.Empty(levels.Right);
    }

    [Fact]
    public async Task AKidHasNeitherHideKidsContentNorThisDeviceNorHousehold()
    {
        var (_, levels) = await Open(kid: true);
        Assert.Equal(["Browsing", "Playback", "Account", "Credits", "Troubleshooting", "What’s new"], Labels(levels.Left));
        Assert.DoesNotContain("Hide kids’ content", Labels(levels.Right));
    }

    [Fact]
    public async Task RightGoesInToTheCheckedChoiceAPickSavesAndStaysAndLeftComesBackToTheLineLeft()
    {
        var (settings, levels) = await Open();
        settings.SkipBackSeconds = 60;
        levels.Focused(1);
        levels.Enter();
        Assert.Equal((Rows, 0, "Settings › Playback"), (levels.Level, levels.Focus, levels.Crumbs));
        Assert.Empty(levels.Right);

        levels.Focused(2);
        Assert.Equal(["10 seconds", "20 seconds", "30 seconds", "60 seconds"], Labels(levels.Right));
        levels.Enter();
        Assert.Equal((Choices, 3, "Settings › Playback › Skip back"), (levels.Level, levels.Focus, levels.Crumbs));
        Assert.Equal(["Autoplay", "Skip forward", "Skip back", "Audio language", "Subtitle language"], Labels(levels.Left));

        levels.Focused(1);
        levels.Select();
        Assert.Equal(20, settings.SkipBackSeconds);
        Assert.Equal((Choices, 1), (levels.Level, levels.Focus));
        Assert.Equal([false, true, false, false], levels.Right.Select(c => c.Checked == true));

        Assert.True(levels.Leave());
        Assert.Equal((Rows, 2, "20 seconds"), (levels.Level, levels.Focus, levels.Left[2].Value));
        Assert.True(levels.Leave());
        Assert.Equal((Sections, 1), (levels.Level, levels.Focus));
        Assert.False(levels.Leave());
    }

    [Fact]
    public async Task SelectFlipsABoxWhichRightDoesNotEnter()
    {
        var (settings, levels) = await Open();
        levels.Focused(1);
        levels.Enter();
        levels.Enter();
        Assert.Equal(Rows, levels.Level);
        levels.Select();
        Assert.False(settings.Autoplay);
        Assert.Equal((Rows, false), (levels.Level, levels.Left[0].Checked));
    }

    [Fact]
    public async Task ASettingThatGoesAwayLeavesFocusOnTheSectionsLast()
    {
        var (settings, levels) = await Open();
        settings.RememberProfile = true;
        levels.Focused(4);
        levels.Select();
        Assert.Equal(["Remember profile", "Skip PIN"], Labels(levels.Left));
        levels.Focused(1);
        settings.RememberProfile = false;
        Assert.Equal(["Remember profile"], Labels(levels.Left));
        Assert.Equal((Rows, 0), (levels.Level, levels.Focus));
    }

    [Fact]
    public async Task AHomeRowsListMovesItAndAChoiceTurnedOffGivesFocusToTheFirstEnabled()
    {
        var (settings, levels) = await Open();
        levels.Enter();
        levels.Focused(2);
        levels.Enter();
        Assert.Equal((Choices, 0), (levels.Level, levels.Focus));
        Assert.Equal(["Show on Home", "Move up", "Move down"], Labels(levels.Right));
        Assert.Equal([true, true, true], levels.Right.Select(c => c.Enabled));

        levels.Focused(1);
        levels.Select();
        Assert.Equal(["On now", "Next up"], settings.HomeRows.Take(2).Select(r => r.Label));
        Assert.Equal((Choices, 0), (levels.Level, levels.Focus));
        Assert.Equal([true, false, true], levels.Right.Select(c => c.Enabled));
        Assert.Equal("Settings › Browsing › On now", levels.Crumbs);

        levels.Select();
        Assert.False(settings.HomeRows[0].Enabled);
        Assert.Equal("Hidden", levels.Left[1].Value);
    }

    [Fact]
    public async Task ASectionWithAScreenOfItsOwnOpensIt()
    {
        var (_, levels) = await Open();
        levels.Focused(5);
        levels.Enter();
        levels.Focused(3);
        levels.Select();
        Assert.Equal([new CreditsRoute(), new HouseholdSettingsRoute()], routes);
        Assert.Equal((Sections, 3), (levels.Level, levels.Focus));
    }
}
