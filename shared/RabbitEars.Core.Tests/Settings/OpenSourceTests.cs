using System.Text;
using System.Text.RegularExpressions;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Tests.Session;

namespace RabbitEars.Core.Tests.Settings;

/// <summary>Credits' open-source packages: the list the build embeds, and opening a package's license.</summary>
public partial class OpenSourceTests
{
    public static TheoryData<ClientName> Apps => new() { ClientName.Windows, ClientName.Xbox };

    private static string Wire(ClientName name) => new ClientInfo(name, "1.2.3", "Test").WireName;

    private static Dictionary<string, string> CentralVersions() =>
        PackageVersion().Matches(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Repository", "Directory.Packages.props")))
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

    [GeneratedRegex("""<PackageVersion Include="([^"]+)" Version="([^"]+)" />""")]
    private static partial Regex PackageVersion();

    [Theory]
    [MemberData(nameof(Apps))]
    public void TheBundledListNamesTheCorePackagesAtTheVersionsTheBuildPins(ClientName app)
    {
        var packages = CreditsViewModel.Bundled(Wire(app)).ToDictionary(p => p.Name);
        var pinned = CentralVersions();

        foreach (var core in new[] { "Microsoft.Kiota.Bundle", "CommunityToolkit.Mvvm" })
            Assert.Equal(pinned[core], packages[core].Version);
        // A package the build pins is the version the list names; xunit is the tests'.
        Assert.All(packages.Values.Where(p => pinned.ContainsKey(p.Name)), p => Assert.Equal(pinned[p.Name], p.Version));
        Assert.All(packages.Values, p =>
        {
            Assert.NotEmpty(p.License);
            Assert.NotEmpty(p.Text);
            Assert.StartsWith("Version ", p.Detail, StringComparison.Ordinal);
        });
        Assert.Equal(packages.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase), packages.Keys);
    }

    [Fact]
    public void OnlyTheDesktopShipsWinUiAndTheXboxShipsNeither()
    {
        var windows = CreditsViewModel.Bundled("windows").Select(p => p.Name).ToList();
        var xbox = CreditsViewModel.Bundled("xbox").Select(p => p.Name).ToList();

        Assert.Contains("Microsoft.WindowsAppSDK.WinUI", windows);
        Assert.Contains("Microsoft.WindowsAppSDK.Runtime", windows);
        Assert.DoesNotContain(xbox, n => n.StartsWith("Microsoft.WindowsAppSDK", StringComparison.Ordinal));
        Assert.Subset(windows.ToHashSet(), xbox.ToHashSet());
    }

    private const string Two = """
        [{"name":"Beta","version":"2.0","license":"MIT","url":"https://example.test/beta","text":"Beta text","apps":["windows","xbox"]},
         {"name":"Alpha","version":"1.0","license":"Apache-2.0","url":"not a link","text":"Alpha text","apps":["windows"]}]
        """;

    [Fact]
    public void AnAppReadsOnlyThePackagesItShipsAndAnOddLinkIsLeftOut()
    {
        var windows = CreditsViewModel.Read(new MemoryStream(Encoding.UTF8.GetBytes(Two)), "windows");
        var xbox = CreditsViewModel.Read(new MemoryStream(Encoding.UTF8.GetBytes(Two)), "xbox");

        Assert.Equal(
            [new OpenSourcePackage("Beta", "2.0", "MIT", new Uri("https://example.test/beta"), "Beta text"), new OpenSourcePackage("Alpha", "1.0", "Apache-2.0", null, "Alpha text")],
            windows);
        Assert.Equal(["Beta"], xbox.Select(p => p.Name));
        Assert.Equal("Version 2.0 \u00B7 MIT", windows[0].Detail);
    }

    [Theory]
    [InlineData("""[{"name":"Beta"}]""")]
    [InlineData("""[{"name":null,"version":"1","license":"MIT","url":"","text":"t","apps":["windows"]}]""")]
    [InlineData("""{"name":"Beta"}""")]
    [InlineData("not json")]
    public void AMalformedListReadsAsEmpty(string json) =>
        Assert.Empty(CreditsViewModel.Read(new MemoryStream(Encoding.UTF8.GetBytes(json)), "windows"));

    [Fact]
    public async Task OpeningAPackageShowsItsLicenseUntilItIsClosed()
    {
        var (session, server, _) = await SettingsTests.Settings(client: new ClientInfo(ClientName.Xbox, "1.2.3", "Test"));
        server.Json("GET", "/credits", """{"sources":[],"extensions":[]}""");
        var credits = (CreditsViewModel)Screens.Create(new CreditsRoute(), session);
        await credits.AppearAsync();

        Assert.Null(credits.Opened);
        credits.OpenCommand.Execute(credits.Packages[1]);
        Assert.Same(credits.Packages[1], credits.Opened);
        credits.CloseCommand.Execute(null);
        Assert.Null(credits.Opened);
    }

    [Fact]
    public async Task AFailureOfTheServersSourcesLeavesThePackagesReadable()
    {
        var (session, server, _) = await SettingsTests.Settings();
        server.On("GET", "/credits", _ => FakeServer.Answer(503));
        var credits = (CreditsViewModel)Screens.Create(new CreditsRoute(), session);
        await credits.AppearAsync();

        Assert.NotNull(credits.Error);
        Assert.Empty(credits.Sources);
        Assert.NotEmpty(credits.Packages);
    }
}
