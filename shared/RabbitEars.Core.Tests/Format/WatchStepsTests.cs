using System.Text.Json;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Tests.Format;

public class WatchStepsTests
{
    private static JsonElement Cases => JsonDocument.Parse(Contract.Resource("watch-step.json")).RootElement;

    public static TheoryData<string, bool, long, long?, int> Titles()
    {
        var data = new TheoryData<string, bool, long, long?, int>();
        foreach (var c in Cases.GetProperty("titles").EnumerateArray())
            data.Add(c.GetProperty("name").GetString()!, c.GetProperty("watched").GetBoolean(), c.GetProperty("positionMs").GetInt64(),
                c.GetProperty("durationMs") is { ValueKind: JsonValueKind.Number } d ? d.GetInt64() : null, c.GetProperty("step").GetInt32());
        return data;
    }

    public static TheoryData<string, int, int, bool, int> Containers()
    {
        var data = new TheoryData<string, int, int, bool, int>();
        foreach (var c in Cases.GetProperty("containers").EnumerateArray())
            data.Add(c.GetProperty("name").GetString()!, c.GetProperty("total").GetInt32(), c.GetProperty("watched").GetInt32(),
                c.GetProperty("started").GetBoolean(), c.GetProperty("step").GetInt32());
        return data;
    }

    [Fact]
    public void ReadsEveryRecordedCase()
    {
        Assert.NotEmpty(Titles());
        Assert.NotEmpty(Containers());
    }

    [Theory]
    [MemberData(nameof(Titles))]
    public void StepsATitleAsTheServerDoes(string name, bool watched, long positionMs, long? durationMs, int step)
    {
        Assert.NotEmpty(name);
        Assert.Equal(step, WatchSteps.Title(watched, positionMs, durationMs));
    }

    [Theory]
    [MemberData(nameof(Containers))]
    public void StepsAContainerAsTheServerDoes(string name, int total, int watched, bool started, int step)
    {
        Assert.NotEmpty(name);
        Assert.Equal(step, WatchSteps.Container(total, watched, started));
    }

    [Fact]
    public void ANegativeWatchedCountWithAStartedTitleStillSteps() =>
        Assert.Equal(5, WatchSteps.Container(10, -3, true));

    [Theory]
    [InlineData(0, "Unwatched", "Mark as Watched", true)]
    [InlineData(5, "5% watched", "Mark as Watched", true)]
    [InlineData(95, "95% watched", "Mark as Watched", true)]
    [InlineData(100, "Watched", "Mark as Unwatched", false)]
    public void LabelsAStepAndItsToggle(int step, string label, string button, bool toggled)
    {
        Assert.Equal(label, WatchSteps.Label(step));
        Assert.Equal(button, WatchSteps.ButtonLabel(step));
        Assert.Equal(toggled, WatchSteps.Toggled(step));
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(35, false, true)]
    [InlineData(100, true, false)]
    public void ClassifiesAStep(int step, bool watched, bool partial)
    {
        Assert.Equal(watched, WatchSteps.IsWatched(step));
        Assert.Equal(partial, WatchSteps.IsPartial(step));
    }

    [Theory]
    [InlineData(-4, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 5)]
    [InlineData(5, 5)]
    [InlineData(51, 55)]
    [InlineData(99, 100)]
    [InlineData(240, 100)]
    public void SnapsAStepUpToTheGridOfFives(int step, int snapped) => Assert.Equal(snapped, WatchSteps.Snap(step));
}
