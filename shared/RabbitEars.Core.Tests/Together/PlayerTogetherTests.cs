using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Playback;
using RabbitEars.Core.Tests.Sync;

namespace RabbitEars.Core.Tests.Together;

/// <summary>The video player in a Watch together, through the real player view model.</summary>
public class PlayerTogetherTests
{
    private const string Session = "01a2cfb3-653a-77de-a809-83e7fac40b77";
    private const string FileId = "01a2cfb3-6506-71c7-a749-efe566e1dc9a";

    private static readonly string Stream = $$"""
        {"sessionId":"{{Session}}","mediaFileId":"{{FileId}}","entry":{"position":0,"verdict":"direct_play"},
         "streamUrl":"/api/v2/streams/k1/0/file","streamKey":"k1","streamKind":"file","positionMs":60000,
         "negotiated":{"bitrate":8000000,"width":1920,"height":1080,"verdict":"direct_play"},"sidecars":[]}
        """;

    private static readonly string File = $$"""
        {"id":"{{FileId}}","itemId":"{{Room.Item}}","durationMs":5400000,"tracks":[],"chapters":[],"segments":[]}
        """;

    private sealed record Setup(PlayerViewModel Vm, FakePlayer Player, FakeServer Server, SharedState Room, SignedIn SignedIn);

    private static FakeServer Server() => new FakeServer()
        .Json("POST", "/playback/sessions", Stream, 201)
        .Json("GET", "/media-files/{id}", File)
        .On("PUT", "/playback/sessions/{id}/position", _ => FakeServer.Answer(204))
        .On("DELETE", "/playback/sessions/{id}", _ => FakeServer.Answer(204))
        .Json("POST", "/playback/sessions/{id}/events", """{"action":"continue"}""");

    /// <summary>The player opened for a Watch together that plays from 60 s, as details open it.</summary>
    private static async Task<Setup> Open(string state, Action<SqliteConnection>? replica = null)
    {
        var server = Server();
        var room = new SharedState(server, state, 1);
        var signedIn = server.SignIn(Room.Profile(), time: new ManualTime(Room.Start));
        await CatalogRowsTests.Seed(signedIn.Sync.Replica, db =>
        {
            db.Execute("INSERT INTO media_segment (id, media_file_id, kind, start_ms, end_ms, source) VALUES (?2, ?1, 'intro', 60000, 120000, 'chapter')",
                Guid.Parse(FileId), Guid.CreateVersion7());
            replica?.Invoke(db);
        });
        var vm = new PlayerViewModel(signedIn, new PlayerRoute(new PlayRequest(Guid.Parse(Room.Item)) { WatchTogetherId = Guid.Parse(Room.Id), PositionMs = 60_000 }));
        var player = new FakePlayer();
        vm.Attach(player, new DeviceFacts(ClientName.Windows, 1920, 1080));
        await vm.AppearAsync();
        await Wait.Until(() => server.Sent("GET", "/watch-together/{id}").Count > 1 && player.Opened.Count == 1);
        return new Setup(vm, player, server, room, signedIn);
    }

    /// <summary>The platform player opens paused, as it does once its stream is loaded.</summary>
    private static async Task<Setup> Loaded(string state, Action<SqliteConnection>? replica = null)
    {
        var s = await Open(state, replica);
        s.Player.Pause();
        return s;
    }

    [Fact]
    public async Task AMemberLoadsPausedAndPlaysFromTheSharedPositionOnceItCan()
    {
        await UiThread.Enter();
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
        await UiThread.Enter();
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
        await UiThread.Enter();
        var s = await Loaded(Room.State(1, playing: true, positionMs: 60_000), db => db.Execute("UPDATE account SET intro_skip = 'auto' WHERE id = ?1", Room.Me));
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
        await UiThread.Enter();
        var s = await Loaded(Room.State(1, playing: true, positionMs: 60_000));
        await s.Vm.CloseCommand.ExecuteAsync(null);
        await Wait.Until(() => s.Server.Sent("DELETE", "/watch-together/{id}").Count == 1);
        Assert.Contains("scope=self", s.Server.Sent("DELETE", "/watch-together/{id}")[0].Query);
        Assert.Single(s.Server.Sent("DELETE", "/playback/sessions/{id}"));
        Assert.False(s.Vm.Together?.InSync);
    }

    [Fact]
    public async Task TheTitlesEndLeavesWithoutUpNext()
    {
        await UiThread.Enter();
        var s = await Loaded(Room.State(1, playing: true, positionMs: 60_000));
        s.Server.Json("GET", "/profiles/{id}/up-next/{id}", """{"itemId":"01a2cbfa-0000-7000-8000-000000000005","title":"Salt and Ember","kind":"movie"}""");
        var backs = 0;
        s.SignedIn.Navigator.BackRequested += () => backs++;
        s.Player.End();
        await Wait.Until(() => backs == 1);
        Assert.False(s.Vm.ShowsUpNext);
        Assert.Empty(s.Server.Sent("GET", "/profiles/{id}/up-next/{id}"));
        Assert.Single(s.Server.Sent("DELETE", "/playback/sessions/{id}"));
    }

    [Fact]
    public async Task EndedByAnotherClosesThePlayerSayingWho()
    {
        await UiThread.Enter();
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

    [Fact]
    public async Task WatchTogetherFromPlayingOnOpensOneFromThatSessionAndPlaysInItFromItsPosition()
    {
        await UiThread.Enter();
        const string theirs = "01a2cbfa-0000-7000-8000-00000000000d";
        var server = Server()
            .Json("GET", "/playback/sessions", $$"""{"items":[{"id":"{{theirs}}","deviceName":"Kitchen iPad","positionMs":125000,"thisDevice":false}]}""")
            .Json("POST", "/watch-together", Room.State(1, positionMs: 125_000), 201);
        _ = new SharedState(server, Room.State(1, positionMs: 125_000), 1);
        var vm = new PlayerViewModel(server.SignIn(Room.Profile(), time: new ManualTime(Room.Start)), new PlayerRoute(new PlayRequest(Guid.Parse(Room.Item))));
        var player = new FakePlayer();
        vm.Attach(player, new DeviceFacts(ClientName.Windows, 1920, 1080));
        await vm.AppearAsync();
        Assert.Equal("Playing on Kitchen iPad at 2:05", vm.HandoffText);
        Assert.Null(vm.Together);
        await vm.WatchTogetherCommand.ExecuteAsync(null);
        var opened = Assert.Single(server.Sent("POST", "/watch-together")).Json;
        Assert.Equal(Room.Item, opened.GetProperty("itemId").GetString());
        Assert.Equal(theirs, opened.GetProperty("fromSessionId").GetString());
        Assert.Null(vm.HandoffText);
        Assert.Equal(125_000, Assert.Single(server.Sent("POST", "/playback/sessions")).Json.GetProperty("positionMs").GetInt64());
        Assert.Equal("In sync with Helga", vm.Together?.SyncLabel);
        await Wait.Until(() => server.Sent("GET", "/watch-together/{id}").Count > 0);
        Assert.Empty(server.Sent("POST", "/playback/sessions/{id}/move"));
    }

    [Fact]
    public async Task OneAnotherDeviceOpenedFromThisPlayersSessionIsJoinedAndPlaysForBothFromHere()
    {
        await UiThread.Enter();
        const string other = "01a2cbfa-0000-7000-8000-00000000000e";
        var server = Server().Json("POST", "/watch-together/{id}/join", Room.State(1));
        _ = new SharedState(server, Room.State(2, playing: true, positionMs: 300_000), 2);
        var signedIn = server.SignIn(Room.Profile(), time: new ManualTime(Room.Start));
        var vm = new PlayerViewModel(signedIn, new PlayerRoute(new PlayRequest(Guid.Parse(Room.Item)) { PositionMs = 60_000 }));
        var player = new FakePlayer();
        vm.Attach(player, new DeviceFacts(ClientName.Windows, 1920, 1080));
        await vm.AppearAsync();
        player.Move(300_000);
        Event Opened(string session) => new() { Kind = EventKind.Watch_together, Change = "opened", WatchTogetherId = Guid.Parse(Room.Id), SessionId = Guid.Parse(session) };
        signedIn.Live.Dispatch(Opened(other));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Empty(server.Sent("POST", "/watch-together/{id}/join"));
        signedIn.Live.Dispatch(Opened(Session));
        await Wait.Until(() => server.Sent("POST", "/playback/sessions").Count == 2);
        Assert.Contains("waits=true", Assert.Single(server.Sent("POST", "/watch-together/{id}/join")).Query);
        var state = server.Sent("PUT", "/watch-together/{id}/state")[0];
        Assert.True(state.Json.GetProperty("playing").GetBoolean());
        Assert.Equal(300_000, state.Json.GetProperty("positionMs").GetInt64());
        Assert.Contains("waits=true", state.Query);
        Assert.Contains("positionMs=300000", Assert.Single(server.Sent("DELETE", "/playback/sessions/{id}")).Query);
        Assert.Equal(300_000, server.Sent("POST", "/playback/sessions")[1].Json.GetProperty("positionMs").GetInt64());
        Assert.NotNull(vm.Together);
        Assert.False(vm.HasNext);
    }
}
