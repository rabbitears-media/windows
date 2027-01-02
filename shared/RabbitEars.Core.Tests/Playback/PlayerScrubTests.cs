using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using static RabbitEars.Core.Playback.ScrubDirection;

namespace RabbitEars.Core.Tests.Playback;

public class PlayerScrubTests
{
    private static readonly Guid Profile = Guid.Parse("01a2d45c-70be-7269-8fa1-7139b049beed");

    private readonly ManualTime time = new(new DateTimeOffset(2026, 12, 31, 18, 0, 0, TimeSpan.Zero));
    private readonly FakePlayer player = new() { DurationMs = 5_400_000 };

    // The recorded movie, at 10:00, skipping back 10 s and forward 30 s.
    private async Task<(PlayerViewModel Vm, PlayerScrub Scrub)> Open(bool playing = true, bool moved = true)
    {
        var me = new Me { ActiveProfileId = Profile, Profiles = [new Account { Id = Profile, SkipBackSeconds = 10, SkipForwardSeconds = 30 }] };
        var vm = new PlayerViewModel(Contract.Server("current").SignIn(me, time: time), new PlayerRoute(new PlayRequest(Guid.Parse("01a2d45c-7105-70d4-9cd6-001ab393370e"))));
        vm.Attach(player, new DeviceFacts(ClientName.Xbox, 1920, 1080));
        await vm.AppearAsync();
        if (moved) player.Move(600_000);
        if (!playing) player.Pause();
        return (vm, new PlayerScrub(vm, time));
    }

    [Fact]
    public async Task APressPausesAndMovesOnlyTheTargetUntilConfirmPlaysFromIt()
    {
        await UiThread.Enter();
        var (_, scrub) = await Open();
        scrub.Press(Forward);
        Assert.True(scrub.IsScrubbing);
        Assert.Equal(630, scrub.Target);
        Assert.Equal(600, scrub.Origin);
        Assert.Equal(PlayerState.Paused, player.State);
        Assert.Empty(player.Seeks);
        Assert.Equal([new ScrubBadge("+0:30")], scrub.Badges);
        Assert.Equal(PlayerScrub.ConfirmHint, scrub.Hint);
        Assert.True(scrub.Confirm());
        Assert.Equal([630_000], player.Seeks);
        Assert.Equal(PlayerState.Playing, player.State);
        Assert.False(scrub.IsScrubbing);
        Assert.Empty(scrub.Badges);
        Assert.Null(scrub.Hint);
        Assert.False(scrub.Confirm());
    }

    [Fact]
    public async Task CancelGoesBackToWhereItBeganPlayingOnOnlyIfItWas()
    {
        await UiThread.Enter();
        var (_, scrub) = await Open();
        scrub.Press(Back);
        scrub.Press(Back);
        Assert.Equal(570, scrub.Target);
        Assert.True(scrub.Cancel());
        Assert.Empty(player.Seeks);
        Assert.Equal(PlayerState.Playing, player.State);
        Assert.False(scrub.Cancel());

        var (_, paused) = await Open(playing: false);
        paused.Press(Forward);
        Assert.True(paused.Cancel());
        Assert.Equal(PlayerState.Paused, player.State);
    }

    [Fact]
    public async Task QuickPressesShowTheTotalInAmberAndWhatTheNextPressMoves()
    {
        await UiThread.Enter();
        var (_, scrub) = await Open();
        scrub.Press(Forward);
        scrub.Press(Forward);
        Assert.Equal(690, scrub.Target);
        Assert.Equal([new ScrubBadge("+1:30", Amber: true), new ScrubBadge("next press 1 min 30 s")], scrub.Badges);
    }

    [Fact]
    public async Task AHeldKeyScansOnTheClockUntilReleased()
    {
        await UiThread.Enter();
        var (_, scrub) = await Open();
        scrub.Press(Forward);
        await Wait.Ticking(time, () => scrub.Target > 630);
        Assert.Equal(640, scrub.Target);
        Assert.Equal([new ScrubBadge("40 s a second", Amber: true, Dots: "●○○○"), new ScrubBadge("+0:40")], scrub.Badges);
        Assert.Equal(PlayerScrub.ScanHint, scrub.Hint);
        scrub.Release();
        Assert.Equal(PlayerScrub.ConfirmHint, scrub.Hint);
        Assert.Equal([new ScrubBadge("+0:40")], scrub.Badges);
        for (var i = 0; i < 8; i++) time.Advance(TimeSpan.FromMilliseconds(250));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(640, scrub.Target);
        Assert.Empty(player.Seeks);
    }

    [Fact]
    public async Task NothingScrubsBeforeTheTitlesLengthIsKnown()
    {
        await UiThread.Enter();
        var (_, scrub) = await Open(moved: false);
        scrub.Press(Forward);
        Assert.False(scrub.IsScrubbing);
        Assert.Equal(PlayerState.Playing, player.State);
    }
}
