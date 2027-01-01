using RabbitEars.Core.Playback;
using static RabbitEars.Core.Playback.ScrubDirection;

namespace RabbitEars.Core.Tests.Playback;

public class RemoteScrubTests
{
    private const long Duration = 600_000;

    // Back 10 s, forward 30 s, so a swapped direction fails.
    private static RemoteScrub Scrub() => new(backSeconds: 10, forwardSeconds: 30);

    [Fact]
    public void APressMovesByThatDirectionsSkip()
    {
        Assert.Equal(330_000, Scrub().Press(Forward, 0, 300_000, Duration));
        Assert.Equal(290_000, Scrub().Press(Back, 0, 300_000, Duration));
    }

    [Fact]
    public void QuickPressesGrowToSixStepsAndNoFurther()
    {
        var s = Scrub();
        var targets = Enumerable.Range(0, 8).Select(i => s.Press(Back, i * 600L, 500_000, Duration)).ToList();
        int[] moved = [10, 30, 60, 100, 150, 210, 270, 330];
        Assert.Equal(moved.Select(m => 500_000L - m * 1000), targets);
    }

    [Fact]
    public void TurningOrWaitingPastTheGapStartsOverAtOneStep()
    {
        var s = Scrub();
        s.Press(Back, 0, 300_000, Duration);
        Assert.Equal(320_000, s.Press(Forward, 100, 300_000, Duration));
        Assert.Equal(310_000, s.Press(Back, 701, 300_000, Duration));
    }

    [Fact]
    public void MediaPressesMoveAtLeastThreeStepsAndGrowFromThere()
    {
        var s = Scrub();
        Assert.Equal(390_000, s.Press(Forward, 0, 300_000, Duration, media: true));
        Assert.Equal(510_000, s.Press(Forward, 100, 300_000, Duration, media: true));
    }

    [Fact]
    public void TheTargetStaysWithinTheTitle()
    {
        Assert.Equal(0, Scrub().Press(Back, 0, 4_000, Duration));
        Assert.Equal(Duration, Scrub().Press(Forward, 0, Duration - 5_000, Duration));
    }

    [Fact]
    public void ScanStagesChangeAtTheirThresholds()
    {
        Assert.Null(RemoteScrub.Stage(499));
        Assert.Equal([1, 1, 2, 2, 3, 3, 4], new long[] { 500, 1_999, 2_000, 3_999, 4_000, 7_999, 8_000 }.Select(ms => RemoteScrub.Stage(ms)!.Number));
        Assert.Equal([10, 30, 60, 150], new long[] { 500, 2_000, 4_000, 8_000 }.Select(ms => RemoteScrub.Stage(ms)!.MoveSeconds));
        Assert.Equal("10 min a second", RemoteScrub.Stage(8_000)!.Speed);
        Assert.Equal(2, RemoteScrub.Stage(500, least: 2)!.Number);
        Assert.Equal(3, RemoteScrub.Stage(4_000, least: 2)!.Number);
        Assert.Null(RemoteScrub.Stage(499, least: 2));
    }

    [Fact]
    public void AHeldPressScansByTheRampAndStopsOnRelease()
    {
        var s = Scrub();
        s.Press(Back, 0, 400_000, Duration);
        Assert.Null(s.Scan(499));
        Assert.Equal(380_000, s.Scan(500));
        Assert.Equal(230_000, s.Scan(8_000));
        s.Release();
        Assert.Null(s.Scan(8_250));
        Assert.Null(s.Scanning(8_250));
    }

    [Fact]
    public void AScanHaltsAtEitherEnd()
    {
        var s = Scrub();
        s.Press(Back, 0, 15_000, Duration);
        Assert.Equal(0, s.Scan(500));
        Assert.Null(s.Scan(750));
        Assert.False(s.Changing(750));
        var end = Scrub();
        end.Press(Forward, 0, Duration - 35_000, Duration);
        Assert.Equal(Duration, end.Scan(500));
        Assert.Null(end.Scan(750));
    }

    [Fact]
    public void TheNextStepHintLastsTheQuickGapOnceGrowing()
    {
        var s = Scrub();
        s.Press(Forward, 1_000, 100_000, Duration);
        Assert.True(s.Changing(1_100));
        s.Release();
        Assert.Null(s.NextStep(1_100));
        Assert.False(s.Changing(1_100));
        s.Press(Forward, 1_100, 100_000, Duration);
        s.Release();
        Assert.Equal(90, s.NextStep(1_700));
        Assert.False(s.Changing(1_100 + RemoteScrub.QuickGapMs + 1));
    }

    [Fact]
    public void ConfirmGivesTheTargetAndCancelTheOrigin()
    {
        var s = Scrub();
        s.Press(Forward, 0, 100_000, Duration, playing: false);
        s.Press(Forward, 100, 100_000, Duration);
        Assert.Equal(190_000, s.Confirm());
        Assert.Null(s.Confirm());
        s.Press(Back, 5_000, 200_000, Duration);
        Assert.Equal(200_000, s.Cancel());
        Assert.True(s.PlayingBefore);
        Assert.Null(s.Cancel());
    }

    [Fact]
    public void AmountsAndTotalsReadAsTheBadgesShowThem()
    {
        Assert.Equal(["40 s", "1 min", "2 min 30 s"], new[] { 40, -60, 150 }.Select(RemoteScrub.Amount));
        Assert.Equal(["+1:00", "-0:30"], new[] { 60, -30 }.Select(RemoteScrub.Total));
    }
}
