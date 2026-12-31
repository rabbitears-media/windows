using RabbitEars.Core.Tests.Playback;
using RabbitEars.Core.Together;

namespace RabbitEars.Core.Tests.Together;

public class WatchTogetherSyncTests
{
    private sealed record Setup(WatchTogetherSync Sync, FakeSyncPlayer Player, FakeServer Server, SharedState Room, ManualTime Time)
    {
        public IReadOnlyList<Sent> Polls => Server.Sent("GET", "/watch-together/{id}");

        public IReadOnlyList<Sent> States => Server.Sent("PUT", "/watch-together/{id}/state");

        public IReadOnlyList<Sent> Reports => Server.Sent("PUT", "/watch-together/{id}/readiness");
    }

    /// <summary>A sync started on the state, its three clock samples taken and its first held poll out.</summary>
    private static async Task<Setup> Started(string state, int version, FakeSyncPlayer? player = null, FakeServer? server = null)
    {
        var time = new ManualTime(Room.Start);
        server ??= new FakeServer();
        var room = new SharedState(server, state, version);
        player ??= new FakeSyncPlayer();
        var sync = new WatchTogetherSync(server.SignIn(Room.Profile(), time: time), Guid.Parse(Room.Id), player);
        sync.Start();
        var setup = new Setup(sync, player, server, room, time);
        await Wait.Until(() => setup.Polls.Count == WatchTogetherSync.Samples + 1);
        return setup;
    }

    [Fact]
    public async Task ItSamplesTheServersClockThenHoldsAPollForTheNextVersion()
    {
        // The server's clock reads 5 s ahead; the play took effect 3 s into it at 60 s.
        var s = await Started(Room.State(4, playing: true, positionMs: 60_000, at: 3000, serverAt: 5000), 4);
        Assert.Equal(5000, s.Sync.OffsetMs);
        Assert.All(s.Polls.Take(3), p => Assert.DoesNotContain("afterVersion", p.Query));
        Assert.All(s.Polls, p => Assert.Contains("waits=true", p.Query));
        Assert.Contains("afterVersion=4", s.Polls[3].Query);
        Assert.Contains("rttMs=0", s.Polls[3].Query);
        // Playing, it plays and seeks once to where the shared position has run on to: 60 s + (5 s - 3 s).
        Assert.False(s.Player.Paused);
        Assert.Equal([62_000L], s.Player.Seeks);
        Assert.Equal([(62_000L, -62_000L)], s.Player.Jumps);
        Assert.Equal("In sync with Helga", s.Sync.SyncLabel);
        Assert.Equal("Helga is still watching Dune.", s.Sync.StillWatching);
    }

    [Theory]
    [InlineData(400, false, false)]
    [InlineData(-600, false, true)]
    [InlineData(2500, true, false)]
    [InlineData(-3500, true, true)]
    public async Task APlayingPlayerSeeksOnlyPastTheDriftAllowance(long off, bool transcoding, bool seeks)
    {
        var player = new FakeSyncPlayer { Paused = false, PositionMs = 62_000 + off, Transcoding = transcoding };
        var s = await Started(Room.State(1, playing: true, positionMs: 60_000, at: -2000), 1, player);
        Assert.Equal(seeks ? [62_000L] : new List<long>(), s.Player.Seeks);
    }

    [Fact]
    public async Task TheTimedCheckCorrectsDriftOnlyAfterTheLastSeekSettled()
    {
        var player = new FakeSyncPlayer { Paused = false, PositionMs = 50_000 };
        var s = await Started(Room.State(1, playing: true, positionMs: 60_000), 1, player);
        Assert.Equal([60_000L], s.Player.Seeks);
        // The player fell 1 s behind right after its seek: left to settle for 3 s, then corrected.
        s.Player.PositionMs = 59_000;
        s.Time.Advance(TimeSpan.FromSeconds(2));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Single(s.Player.Seeks);
        await Wait.Ticking(s.Time, () => s.Player.Seeks.Count == 2);
        Assert.True(s.Player.Seeks[1] > 62_000);
    }

    [Fact]
    public async Task TheViewersPauseIsSentWithItsPositionAndPausesTheOthersAtItsInstant()
    {
        var player = new FakeSyncPlayer { Paused = false, PositionMs = 60_000 };
        var s = await Started(Room.State(1, playing: true, positionMs: 60_000), 1, player);
        s.Server.Json("PUT", "/watch-together/{id}/state", Room.State(2, playing: false, positionMs: 60_000, at: 300, more: $$""","pausedById":"{{Room.Me}}","pausedByName":"Alex" """));
        s.Player.Paused = true;
        s.Sync.Local();
        await Wait.Until(() => s.States.Count == 1);
        var sent = s.States[0];
        Assert.False(sent.Json.GetProperty("playing").GetBoolean());
        Assert.Equal(60_000, sent.Json.GetProperty("positionMs").GetInt64());
        Assert.Contains("waits=true", sent.Query);
        // Its own pause is no notice.
        await Wait.Until(() => s.Sync.State?.Version == 2);
        Assert.Null(s.Sync.Notice);
    }

    [Fact]
    public async Task TheViewersPlayWaitsForTheInstantEveryMemberStartsAt()
    {
        var s = await Started(Room.State(1, playing: false, positionMs: 30_000), 1, new FakeSyncPlayer { PositionMs = 30_000 });
        s.Server.Json("PUT", "/watch-together/{id}/state", Room.State(2, playing: true, positionMs: 30_000, at: 500));
        s.Player.Paused = false;
        s.Sync.Local();
        Assert.True(s.Player.Paused);
        await Wait.Until(() => s.Sync.State?.Version == 2);
        Assert.True(s.Sync.State?.Playing);
        Assert.True(s.Player.Paused);
        await Wait.Ticking(s.Time, () => !s.Player.Paused);
        Assert.True(s.Time.GetUtcNow() >= Room.Start.AddMilliseconds(500));
        Assert.True(s.States[0].Json.GetProperty("playing").GetBoolean());
    }

    [Fact]
    public async Task OnlyAMoveOfMoreThanTwoSecondsIsTheViewersSeek()
    {
        var player = new FakeSyncPlayer { Paused = false, PositionMs = 60_000 };
        var s = await Started(Room.State(1, playing: true, positionMs: 60_000), 1, player);
        s.Player.PositionMs = 61_500;
        s.Sync.Local();
        Assert.Empty(s.States);
        s.Player.PositionMs = 90_000;
        s.Sync.Local();
        await Wait.Until(() => s.States.Count == 1);
        Assert.True(s.States[0].Json.GetProperty("playing").GetBoolean());
        Assert.Equal(90_000, s.States[0].Json.GetProperty("positionMs").GetInt64());
    }

    [Fact]
    public async Task AHoldSeeksToItsFrameAndReportsEachChangeOfReadinessOnce()
    {
        var devices = Room.HoldDevice(Room.Me.ToString(), "Alex", "opening", thisDevice: true) + "," + Room.HoldDevice(Room.Helga, "Helga", "ready");
        var player = new FakeSyncPlayer { Loaded = Loaded.Buffering };
        var s = await Started(Room.State(3, positionMs: 90_000, hold: Room.Hold(90_000, devices)), 3, player);
        Assert.Equal([90_000L], s.Player.Seeks);
        Assert.True(s.Player.Paused);
        await Wait.Until(() => s.Reports.Count == 1);
        Assert.Equal(Room.HoldId, s.Reports[0].Json.GetProperty("holdId").GetString());
        Assert.Equal("buffering", s.Reports[0].Json.GetProperty("status").GetString());
        s.Sync.Ready();
        s.Player.Loaded = Loaded.Ready;
        s.Sync.Ready();
        await Wait.Until(() => s.Reports.Count == 2);
        Assert.Equal("ready", s.Reports[1].Json.GetProperty("status").GetString());
        s.Sync.Ready();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(2, s.Reports.Count);
    }

    [Fact]
    public async Task TheWaitingCardShowsAfterASecondAndTicksEveryoneAsAllStart()
    {
        var devices = Room.HoldDevice(Room.Me.ToString(), "Alex", "ready", thisDevice: true) + ","
            + """{"accountId":"01a2cbfa-0000-7000-8000-0000000000c1","name":"Helga","deviceName":"iPad","status":"not_responding","thisDevice":false}""";
        var s = await Started(Room.State(3, positionMs: 90_000, hold: Room.Hold(90_000, devices)), 3, new FakeSyncPlayer { PositionMs = 90_000 });
        Assert.False(s.Sync.ShowsWaiting);
        await Wait.Ticking(s.Time, () => s.Sync.ShowsWaiting);
        Assert.Equal([new WaitingRow("0", "Alex", "(ready)", true, false, false), new WaitingRow("1", "Helga · iPad", "(not responding)", false, false, true)], s.Sync.Waiting);
        s.Room.Set(Room.State(4, playing: true, positionMs: 90_000, at: 300), 4);
        // The state is kept before it is painted, so wait for the painting itself.
        await Wait.Until(() => s.Sync.Waiting.ToArray().All(r => r.Details == "(ready)"));
        Assert.True(s.Sync.ShowsWaiting);
        await Wait.Ticking(s.Time, () => !s.Sync.ShowsWaiting);
    }

    [Fact]
    public async Task ACancelledStartHidesTheWaitingCardAtOnce()
    {
        var devices = Room.HoldDevice(Room.Helga, "Helga", "buffering");
        var s = await Started(Room.State(3, positionMs: 90_000, hold: Room.Hold(90_000, devices)), 3, new FakeSyncPlayer { PositionMs = 90_000 });
        await Wait.Ticking(s.Time, () => s.Sync.ShowsWaiting);
        Assert.True(s.Sync.Waiting[0].Busy);
        s.Room.Set(Room.State(4, positionMs: 90_000, more: $$""","pausedById":"{{Room.Helga}}","pausedByName":"Helga" """), 4);
        await Wait.Until(() => !s.Sync.ShowsWaiting);
        Assert.Equal("Helga paused", s.Sync.Notice);
    }

    [Fact]
    public async Task AMemberLeavingIsNamedForAFewSeconds()
    {
        var all = Room.Mine + "," + Room.HelgaMember + "," + Room.JasonMember;
        var s = await Started(Room.State(1, playing: true, members: all), 1, new FakeSyncPlayer { Paused = false });
        Assert.Equal("In sync with Helga and Jason", s.Sync.SyncLabel);
        Assert.Equal("Helga and Jason are still watching Dune.", s.Sync.StillWatching);
        s.Room.Set(Room.State(2, playing: true), 2);
        await Wait.Until(() => s.Sync.Notice == "Jason left");
        Assert.Equal("In sync with Helga", s.Sync.SyncLabel);
        await Wait.Ticking(s.Time, () => s.Sync.Notice is null);
        Assert.True(s.Time.GetUtcNow() >= Room.Start.AddSeconds(4));
    }

    [Fact]
    public async Task EndedByAnotherClosesThePlayerSayingWho()
    {
        var s = await Started(Room.State(1, playing: true), 1);
        s.Room.Set(Room.State(2, status: "ended", more: $$""","endedById":"{{Room.Helga}}","endedByName":"Helga" """), 2);
        await Wait.Until(() => s.Player.Endings.Count == 1);
        Assert.Equal("Helga ended Watch Together", s.Player.Endings[0]);
        Assert.False(s.Sync.InSync);
        Assert.Null(s.Sync.SyncLabel);
        Assert.Empty(s.Server.Sent("DELETE", "/watch-together/{id}"));
    }

    [Fact]
    public async Task AWatchTogetherGoneClosesThePlayerWithoutANotice()
    {
        var server = new FakeServer();
        var s = await Started(Room.State(1, playing: true), 1, server: server);
        server.On("GET", "/watch-together/{id}", _ => FakeServer.Refusal(404, "not_found"));
        s.Room.Set(Room.State(2, playing: true), 2);
        await Wait.Until(() => s.Player.Endings.Count == 1);
        Assert.Null(s.Player.Endings[0]);
    }

    [Fact]
    public async Task AnAnswerOlderThanTheStateHeldIsDropped()
    {
        var server = new FakeServer();
        var s = await Started(Room.State(5, playing: true, positionMs: 60_000), 5, new FakeSyncPlayer { Paused = false, PositionMs = 60_000 }, server);
        server.Json("PUT", "/watch-together/{id}/state", Room.State(4, positionMs: 10_000));
        s.Player.Paused = true;
        s.Sync.Local();
        await Wait.Until(() => s.States.Count == 1);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(5, s.Sync.State?.Version);
        Assert.True(s.Sync.State?.Playing);
    }

    [Fact]
    public async Task UnknownStatusesAreReadAsNothingKnown()
    {
        var devices = """{"accountId":"01a2cbfa-0000-7000-8000-0000000000c1","name":"Helga","status":"waving","thisDevice":false}""";
        var s = await Started(Room.State(1, positionMs: 1000, status: "archived", hold: Room.Hold(1000, devices)).Replace("\"movie\"", "\"concert\""), 1,
            new FakeSyncPlayer { PositionMs = 1000 });
        Assert.True(s.Sync.InSync);
        Assert.Empty(s.Player.Endings);
        await Wait.Ticking(s.Time, () => s.Sync.ShowsWaiting);
        Assert.Equal(new WaitingRow("0", "Helga", "", false, false, false), Assert.Single(s.Sync.Waiting));
    }

    [Theory]
    [InlineData(true, "self")]
    [InlineData(false, "everyone")]
    public async Task LeaveAndEndForAllStopFollowingAndSayWhichToTheServer(bool self, string scope)
    {
        var s = await Started(Room.State(1, playing: true), 1);
        await (self ? s.Sync.LeaveCommand : s.Sync.EndForAllCommand).ExecuteAsync(null);
        var sent = Assert.Single(s.Server.Sent("DELETE", "/watch-together/{id}"));
        Assert.Contains($"scope={scope}", sent.Query);
        Assert.False(s.Sync.InSync);
        Assert.Null(s.Sync.SyncLabel);
        // Stopped: its own leave is never taken for an end.
        s.Room.Set(Room.State(2, status: "ended"), 2);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Empty(s.Player.Endings);
    }

    [Fact]
    public async Task SuspendedItNeitherPollsNorSendsAndResumesBySamplingAgain()
    {
        var s = await Started(Room.State(1, playing: true, positionMs: 60_000), 1, new FakeSyncPlayer { Paused = false, PositionMs = 60_000 });
        s.Sync.Suspend();
        s.Player.Paused = true;
        s.Sync.Local();
        s.Room.Set(Room.State(2, playing: true, positionMs: 60_000), 2);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Empty(s.States);
        var polls = s.Polls.Count;
        s.Sync.Resume();
        await Wait.Until(() => s.Polls.Count >= polls + WatchTogetherSync.Samples);
        Assert.DoesNotContain("afterVersion", s.Polls[polls].Query);
        await Wait.Until(() => !s.Player.Paused);
    }

    [Fact]
    public async Task AFailedPollWaitsLongerEachTimeUpToFifteenSeconds()
    {
        var server = new FakeServer();
        server.On("GET", "/watch-together/{id}", _ => FakeServer.Answer(500));
        var time = new ManualTime(Room.Start);
        var sync = new WatchTogetherSync(server.SignIn(Room.Profile(), time: time), Guid.Parse(Room.Id), new FakeSyncPlayer());
        sync.Start();
        await Wait.Until(() => server.Requests.Count == 1);
        var at = new List<DateTimeOffset>();
        for (var n = 2; n <= 7; n++)
        {
            await Wait.Ticking(time, () => server.Requests.Count == n);
            at.Add(time.GetUtcNow());
        }
        var gaps = at.Zip(at.Skip(1), (a, b) => (b - a).TotalSeconds).ToList();
        Assert.Equal([2, 4, 8, 15, 15], gaps);
        Assert.True(sync.InSync);
    }
}
