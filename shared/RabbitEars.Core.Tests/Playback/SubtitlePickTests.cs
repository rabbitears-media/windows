using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;

namespace RabbitEars.Core.Tests.Playback;

/// <summary>The rule of Account.subtitleMode, against every case the server's fixtures/subtitle-pick.json records.</summary>
public class SubtitlePickTests
{
    public static TheoryData<int> Cases
    {
        get
        {
            using var file = JsonDocument.Parse(Contract.Resource("subtitle-pick.json"));
            var data = new TheoryData<int>();
            for (var i = 0; i < file.RootElement.GetProperty("cases").GetArrayLength(); i++) data.Add(i);
            return data;
        }
    }

    private static string? Text(JsonElement c, string name) => c.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryRecordedCasePicksWhatTheServerPicks(int index)
    {
        using var file = JsonDocument.Parse(Contract.Resource("subtitle-pick.json"));
        var c = file.RootElement.GetProperty("cases")[index];
        var tracks = c.GetProperty("tracks").EnumerateArray().ToList();
        var ids = tracks.Select(t => t.GetProperty("id").GetString()).ToList();
        var mode = Enum.Parse<SubtitleMode>(c.GetProperty("mode").GetString()!, ignoreCase: true);
        string? picked;
        // A track the viewer named wins over the rule, when the file has it.
        if (Text(c, "chosen") is { } chosen) picked = ids.Contains(chosen) ? chosen : null;
        else
        {
            var at = SubtitlePick.Pick(mode, Text(c, "subtitleLanguage"), Text(c, "audioLanguage"), Text(c, "audio"),
                [.. tracks.Select(t => new SubtitleCandidate(Text(t, "language"), Text(t, "title"), t.GetProperty("forced").GetBoolean()))]);
            picked = at is { } i ? ids[i] : null;
        }

        Assert.Equal(Text(c, "pick"), picked);
    }

    [Fact]
    public void TheFixtureHoldsTheCasesThisTestReads()
    {
        using var file = JsonDocument.Parse(Contract.Resource("subtitle-pick.json"));
        Assert.True(file.RootElement.GetProperty("cases").GetArrayLength() >= 80);
    }
}
