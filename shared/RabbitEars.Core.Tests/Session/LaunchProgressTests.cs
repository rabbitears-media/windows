using System.Collections.Concurrent;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Session;

public class LaunchProgressTests
{
    private static readonly TimeSpan Ms = TimeSpan.FromMilliseconds(1);

    private static (string Label, bool Spinning, bool Done)[] Slots(LaunchProgress p) => [.. p.Rows.Select(r => (r.Label, r.Spinning, r.Done))];

    [Fact]
    public async Task EachRowShowsTickedOnlyOnceDoneAndCurrentForARowsTimeAndTheSplashLiftsOnceHandedOffAndCaughtUp()
    {
        var time = new ManualTime();
        var p = new LaunchProgress(time);
        p.Start(LaunchStage.Opening, LaunchStage.Loading, LaunchStage.Home);
        p.Begin(LaunchStage.Opening);
        Assert.Equal([("", false, false), ("Opening your library", true, false), ("Loading movies and shows", false, false)], Slots(p));

        // Not expected, so ahead of the rows not yet begun; the opening is done but has been current only so long.
        p.Begin(LaunchStage.Account);
        time.Advance(LaunchProgress.Row - Ms);
        Assert.Equal("Opening your library", p.Announcement);
        time.Advance(Ms);
        await Kit.Until(() => p.Announcement == "Checking your account");
        Assert.Equal([("Opening your library", false, true), ("Checking your account", true, false), ("Loading movies and shows", false, false)], Slots(p));

        // Handed off at Who's watching: the rows only expected go, and the last shows ticked before the splash lifts.
        p.HandOff();
        time.Advance(LaunchProgress.Row);
        await Kit.Until(() => p.Rows[1].Done);
        Assert.Equal([("Opening your library", false, true), ("Checking your account", false, true), ("", false, false)], Slots(p));
        time.Advance(LaunchProgress.Settle - Ms);
        Assert.True(p.Covering);
        time.Advance(Ms);
        await Kit.Until(() => !p.Covering);
    }

    [Fact]
    public async Task TheRowsSlideUpASlotOnlyAsTheCurrentOneMovesOn()
    {
        var time = new ManualTime();
        var p = new LaunchProgress(time);
        var slid = new List<bool>();
        p.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LaunchProgress.Rows)) slid.Add(p.Slid);
        };
        p.Start(LaunchStage.Opening, LaunchStage.Home);
        p.Begin(LaunchStage.Opening);
        // Not expected, so it takes the next slot in place.
        p.Begin(LaunchStage.Account);
        time.Advance(LaunchProgress.Row);
        await Kit.Until(() => slid.Count == 4);

        // Handed off, the rows only expected go, and the last row stays in the middle slot as it ticks.
        p.HandOff();
        time.Advance(LaunchProgress.Row);
        await Kit.Until(() => slid.Count == 6);
        Assert.Equal([false, false, false, true, false, false], slid);
    }

    [Fact]
    public async Task ASplashWithNoRowsShowsItsLeastTimeThenLifts()
    {
        var time = new ManualTime();
        var p = new LaunchProgress(time);
        p.Start();
        p.HandOff();
        Assert.False(p.HasRows);
        Assert.Equal("Rabbit Ears", p.Announcement);
        time.Advance(LaunchProgress.Bare - Ms);
        Assert.True(p.Covering);
        time.Advance(Ms);
        await Kit.Until(() => !p.Covering);
    }

    [Fact]
    public async Task BrowsingBringsTheSplashBackUntilHomeIsReadyOrPatienceRunsOut()
    {
        var time = new ManualTime();
        var p = new LaunchProgress(time);
        p.Start();
        p.HandOff();
        time.Advance(LaunchProgress.Bare);
        await Kit.Until(() => !p.Covering);

        p.Browse();
        Assert.True(p.Covering);
        Assert.Equal("Loading movies and shows", p.Announcement);
        time.Advance(LaunchProgress.Patience - Ms);
        Assert.True(p.Covering);
        time.Advance(Ms);
        await Kit.Until(() => !p.Covering);
    }

    [Fact]
    public void WhatIsSaidOutsideASplashIsNothing()
    {
        var time = new ManualTime();
        var p = new LaunchProgress(time);
        p.Start();
        p.HandOff();
        p.Begin(LaunchStage.Profile);
        Assert.False(p.HasRows);
    }

    [Fact]
    public async Task ALaunchIsCoveredFromTheStartAndBrowsingAgainUntilHomeIsReady()
    {
        var session = Kit.Session(new Network().Serve(Kit.Https, Kit.Server()), Kit.SignedInStore());
        var said = new ConcurrentQueue<string>();
        session.Launching.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LaunchProgress.Announcement)) said.Enqueue(session.Launching.Announcement);
        };
        Assert.True(session.Launching.Covering);

        var launch = session.LaunchAsync(Kit.Cancel);
        Assert.Equal("Opening your library", session.Launching.Announcement);
        await launch;
        Assert.Equal(Phase.Who, session.Phase);
        await Kit.Until(() => !session.Launching.Covering);
        // With the first snapshot still on its way, Home would say it is downloading the library.
        await session.Sync!.Started;

        await session.Who!.ChooseCommand.ExecuteAsync(session.Who.Profiles.First(p => p.Name == "admin@example.test"));
        Assert.True(session.Launching.Covering);
        Assert.Same(session.Launching, session.SignedIn!.Launching);
        var home = new HomeViewModel(session.SignedIn, new HomeRoute());
        await home.AppearAsync();
        Assert.True(home.Ready);
        await Kit.Until(() => !session.Launching.Covering);
        Assert.Equal(["Opening your library", "Checking your account", "Loading movies and shows", "Getting Home ready"], said.Distinct());
    }
}
