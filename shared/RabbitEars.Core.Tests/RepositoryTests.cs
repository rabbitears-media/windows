using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbitEars.Core.Tests;

/// <summary>What the build promises about the files beside the code.</summary>
public partial class RepositoryTests
{
    private static string Repository(string file) => Path.Combine(AppContext.BaseDirectory, "Repository", file);

    [Fact]
    public void TheApiVersionIsTheSpecsVersion()
    {
        var match = InfoVersion().Match(File.ReadAllText(Repository("openapi.yaml")));
        Assert.True(match.Success);
        Assert.Equal(ClientInfo.ApiVersion, match.Groups[1].Value);
    }

    public static TheoryData<string> Changelogs =>
        [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Repository"), "changelog-*.json").Select(f => Path.GetFileName(f))];

    [Theory]
    [MemberData(nameof(Changelogs))]
    public void AChangelogDateHoldsAtMost12EntriesOfAtMost80Characters(string file)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Repository(file)));
        foreach (var date in json.RootElement.EnumerateArray())
        {
            var changes = date.GetProperty("changes").EnumerateArray().Select(c => c.GetString()!).ToList();
            Assert.True(changes.Count <= 12, $"{date.GetProperty("date")} has {changes.Count} entries");
            Assert.All(changes, c => Assert.True(c.EnumerateRunes().Count() <= 80, $"over 80 characters: {c}"));
        }
    }

    [GeneratedRegex(@"^info:\s*\n(?:  .*\n)*?  version:\s*""?([^""\s]+)", RegexOptions.Multiline)]
    private static partial Regex InfoVersion();
}
