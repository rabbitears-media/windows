using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;
using RabbitEars.Core.Tests.Playback;

namespace RabbitEars.Core.Tests.Together;

/// <summary>The video player in a Watch together, through the real player view model.</summary>
public class PlayerTogetherTests
{
    private const string Session = "01a2cbfa-627a-718a-9c21-1f98e9c1799b";
    private const string FileId = "01a2cbfa-621d-7522-965c-4e69deb1c5d9";

    private static readonly string Stream = $$"""
        {"sessionId":"{{Session}}","mediaFileId":"{{FileId}}","entry":{"position":0,"verdict":"direct_play"},
         "streamUrl":"/api/v2/streams/k1/0/file","streamKey":"k1","streamKind":"file","positionMs":60000,
         "negotiated":{"bitrate":8000000,"width":1920,"height":1080,"verdict":"direct_play"},"sidecars":[]}
        """;

    private static readonly string File = $$"""
        {"id":"{{FileId}}","itemId":"{{Room.Item}}","durationMs":5400000,"tracks":[],"chapters":[],
         "segments":[{"id":"01a2cbfa-0000-7000-8000-00000000000a","kind":"intro","startMs":60000,"endMs":120000}]}
        """;

    private sealed record Setup(PlayerViewModel Vm, FakePlayer Player, FakeServer Server, SharedState Room, SignedIn SignedIn);

    /// <summary>The player opened for a Watch together that plays from 60 s, as details open it.</summary>
    private static async Task<Setup> Open(string state, Action<Account>? profile = null)
    {
        var server = new FakeServer()
            .Json("GET", "/items/{id}", Contract.Read("current", "getItem-movie.json"))
            .Json("POST", "/playback/sessions", Stream, 201)
            .Json("GET", "/media-files/{id}", File)
            .On("PUT", "/playback/sessions/{id}/position", _ => FakeServer.Answer(204))
            .On("DELETE", "/playback/sessions/{id}", _ => FakeServer.Answer(204))
            .Json("POST", "/playback/sessions/{id}/events", """{"action":"continue"}""");
        var room = new SharedState(server, state, 1);
        var me = Room.Profile();
        profile?.Invoke(me.Profiles![0]);
        var signedIn = server.SignIn(me, time: new ManualTime(Room.Start));
        var vm = new PlayerViewModel(signedIn, new PlayerRoute(new PlayRequest(Guid.Parse(Room.Item)) { WatchTogetherId = Guid.Parse(Room.Id), PositionMs = 60_000 }));
        var player = new FakePlayer();
        vm.Attach(player, new DeviceFacts(ClientName.Windows, 1920, 1080));
        await vm.AppearAsync();
        await Wait.Until(() => server.Sent("GET", "/watch-together/{id}").Count > 1 && player.Opened.Count == 1);
        return new Setup(vm, player, server, room, signedIn);
    }

    /// <summary>The platform player opens paused, as it does once its stream is loaded.</summary>
    private static async Task<Setup> Loaded(string state, Action<Account>? profile = null)
    {
        var s = await Open(state, profile);
        s.Player.Pause();
        return s;
    }

    [Fact]
    public async Task AMemberLoadsPausedAndPlaysFromTheSharedPositionOnceItCan()
    {
        var s = await Open(Room.State(1, playing: true, positionMs: 60_000, at: -2000));
        Assert.Equal(60_000, s.Server.Sent("POST", "/playback/sessions")[0].Json.GetProperty("positionMs").GetInt64());
        Assert.Empty(s.Server.Sent("GET", "/playback/sessions"));
        Assert.NotEqual(PlayerState.Playing, s.Player.State);
        s.Player.Pause();
        await Wait.Until(() => s.Player.State == PlayerState.Playing);
        Assert.Equal([62_000L], s.Player.Seeks);
        await Wait.Until(() => s.Server.Sent("POST", "/playback/sessions/{id}/events").Count == 1);
        var jump = s.Server.Sent("POST", "/playback/sessions/{id}/events")[0].Json;
        Assert.Equal("sync_jump", jump.GetProperty("kind").GetString());
        Assert.Equal(-2000, jump.GetProperty("driftMs").GetInt64());
        Assert.Equal("In sync with Helga", s.Vm.Together?.SyncLabel);
        Assert.False(s.Vm.HasNext);
        Assert.Empty(s.Server.Sent("GET", "/profiles/{id}/up-next/{id}"));
        Assert.Empty(s.Server.Sent("PUT", "/watch-together/{id}/state"));
    }

    [Fact]
    public async Task TheViewersPauseGoesToEveryMember()
    {
        var s = await Loaded(Room.State(1, playing: true, positionMs: 60_000));
        await Wait.Until(() => s.Player.State == PlayerState.Playing);
        s.Vm.TogglePlayCommand.Execute(null);
        await Wait.Until(() => s.Server.Sent("PUT", "/watch-together/{id}/state").Count == 1);
        var sent = s.Server.Sent("PUT", "/watch-together/{id}/state")[0].Json;
        Assert.False(sent.GetProperty("playing").GetBoolean());
        Assert.Equal(60_000, sent.GetProperty("positionMs").GetInt64());
    }

    [Fact]
    public async Task AutoShowsTheSkipControlAndASkipIsASeekEveryMemberFollows()
    {
        var s = await Loaded(Room.State(1, playing: true, positionMs: 60_000), p => p.IntroSkip = SkipMode.Auto);
        await Wait.Until(() => s.Player.State == PlayerState.Playing);
        await Wait.Until(() => s.Server.Requests.Any(r => r.Path.StartsWith("/media-files/", StringComparison.Ordinal)));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        s.Player.Move(61_000);
        s.Server.Json("PUT", "/watch-together/{id}/state", Room.State(2, playing: true, positionMs: 120_000, at: 300));
        Assert.Equal("Skip Intro", s.Vm.SkipLabel);
        Assert.Empty(s.Player.Seeks);
        s.Vm.SkipSegmentCommand.Execute(null);
        Assert.Equal([120_000L], s.Player.Seeks);
        await Wait.Until(() => s.Server.Sent("PUT", "/watch-together/{id}/state").Count == 1);
        var sent = s.Server.Sent("PUT", "/watch-together/{id}/state")[0].Json;
        Assert.True(sent.GetProperty("playing").GetBoolean());
        Assert.Equal(120_000, sent.GetProperty("positionMs").GetInt64());
    }

    [Fact]
    public async Task BackLeavesOnThisDeviceAndEndsThePlaybackSession()
    {
        var s = await Loaded(Room.State(1, playing: true, positionMs: 60_000));
        await s.Vm.CloseCommand.ExecuteAsync(null);
        await Wait.Until(() => s.Server.Sent("DELETE", "/watch-together/{id}").Count == 1);
        Assert.Contains("scope=self", s.Server.Sent("DELETE", "/watch-together/{id}")[0].Query);
        Assert.Single(s.Server.Sent("DELETE", "/playback/sessions/{id}"));
        Assert.False(s.Vm.Together?.InSync);
    }

    [Fact]
    public async Task EndedByAnotherClosesThePlayerSayingWho()
    {
        var s = await Loaded(Room.State(1, playing: true, positionMs: 60_000));
        var backs = 0;
        s.SignedIn.Navigator.BackRequested += () => backs++;
        s.Room.Set(Room.State(2, status: "ended", more: $$""","endedById":"{{Room.Helga}}","endedByName":"Helga" """), 2);
        await Wait.Until(() => backs == 1);
        Assert.Equal("Helga ended Watch Together", s.Vm.Notice);
        Assert.Single(s.Server.Sent("DELETE", "/playback/sessions/{id}"));
        Assert.Empty(s.Server.Sent("DELETE", "/watch-together/{id}"));
        Assert.True(s.Player.Closed);
    }
}
