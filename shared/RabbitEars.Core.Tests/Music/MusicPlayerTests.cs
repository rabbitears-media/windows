using RabbitEars.Api.Models;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;
using RabbitEars.Core.Tests.Playback;

namespace RabbitEars.Core.Tests.Music;

/// <summary>An audio player that records what it is asked and plays nothing.</summary>
internal sealed class FakeAudio : IAudioPlayer
{
    public List<(Uri Stream, long PositionMs)> Loads { get; } = [];

    public bool Playing { get; private set; }

    public bool Stopped { get; private set; }

    public long PositionMs { get; set; }

    public double Volume { get; set; } = 1;

    public event Action? PositionChanged;

    public event Action? Ended;

    public event Action<string>? Failed;

    public void Load(Uri stream, long positionMs)
    {
        Loads.Add((stream, positionMs));
        PositionMs = positionMs;
        Stopped = false;
    }

    public void Play() => Playing = true;

    public void Pause() => Playing = false;

    public void Seek(long positionMs)
    {
        PositionMs = positionMs;
        PositionChanged?.Invoke();
    }

    public void Stop()
    {
        Playing = false;
        Stopped = true;
    }

    public void Move(long positionMs)
    {
        PositionMs = positionMs;
        PositionChanged?.Invoke();
    }

    public void End() => Ended?.Invoke();

    public void Fail(string reason) => Failed?.Invoke(reason);
}

public class MusicPlayerTests
{
    private static readonly Guid Profile = Guid.Parse("01a2d45c-70be-7269-8fa1-7139b049beed");

    private readonly FakeServer server = new();
    private readonly FakeAudio audio = new();
    private readonly Dictionary<Guid, int> refusals = [];
    private readonly MusicSong[] songs = [AudioQueueTests.Song("A"), AudioQueueTests.Song("B"), AudioQueueTests.Song("C")];
    private readonly MusicPlayer player;
    private readonly SignedIn signedIn;

    public MusicPlayerTests()
    {
        server.On("POST", "/playback/sessions", s =>
        {
            var item = s.Json.GetProperty("itemId").GetGuid();
            return refusals.TryGetValue(item, out var status)
                ? FakeServer.Refusal(status, "conflict", "The title is unavailable.")
                : FakeServer.Answer(201, Stream(Session(item), s.Json.GetProperty("positionMs").GetInt64()));
        });
        server.On("DELETE", "/playback/sessions/{id}", _ => FakeServer.Answer(204));
        server.On("PUT", "/playback/sessions/{id}/position", _ => FakeServer.Answer(204));
        signedIn = server.SignIn(new Me { ActiveProfileId = Profile });
        player = new MusicPlayer(signedIn, audio, _ => Task.FromResult(new CapabilitySnapshot())) { ShuffleOrder = e => e.Reverse() };
    }

    /// <summary>Each song's session id: its own id with the first digit changed, so a test can tell them apart.</summary>
    internal static Guid Session(Guid? song) => Guid.Parse("5" + song!.Value.ToString()[1..]);

    internal static string Stream(Guid session, long positionMs) =>
        $$$"""{"sessionId":"{{{session}}}","mediaFileId":"01a2d45c-7107-70d4-9276-08aeda967157","entry":{"position":0,"verdict":"direct_play","videoAction":"copy","audioAction":"copy","subtitleAction":"none","bad":false},"streamUrl":"/api/v2/streams/{{{session:N}}}/0/file","streamKey":"{{{session:N}}}","streamKind":"file","positionMs":{{{positionMs}}},"negotiated":{"verdict":"direct_play","width":0,"height":0,"bitrate":0,"audioCodec":"flac","lossless":true},"rungs":[],"sidecars":[],"audio":{"source":{"codec":"flac","lossless":true},"delivered":{"verdict":"direct_play","codec":"flac","lossless":true}},"newField":1}""";

    /// <summary>Waits, at most five seconds, for work the player does off this thread.</summary>
    internal static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    private IEnumerable<Sent> Started => server.Sent("POST", "/playback/sessions");

    private IEnumerable<Sent> Ended => server.Sent("DELETE", "/playback/sessions/{id}");

    [Fact]
    public async Task PlayStartsTheChosenSongAsTheActiveProfileFromItsStart()
    {
        var playlist = Guid.NewGuid();
        await player.PlayAsync(songs, 1, "In Rainbows", playlist);
        var sent = Assert.Single(Started).Json;
        Assert.Equal(Profile, sent.GetProperty("profileId").GetGuid());
        Assert.Equal(songs[1].Id, sent.GetProperty("itemId").GetGuid());
        Assert.Equal(0, sent.GetProperty("positionMs").GetInt64());
        Assert.Equal(playlist, sent.GetProperty("playlistId").GetGuid());
        Assert.Equal(new Uri($"https://media.example.com/api/v2/streams/{Session(songs[1].Id):N}/0/file"), Assert.Single(audio.Loads).Stream);
        Assert.True(audio.Playing);
        Assert.True(player.IsPlaying);
        Assert.Equal("Pause", player.PlayPauseLabel);
        Assert.Equal("B", player.Title);
        Assert.Equal("Radiohead · In Rainbows", player.Subtitle);
        Assert.Equal(songs[1].Id, player.PlayingSongId);
        Assert.Equal("Playing from In Rainbows", player.PlayingFrom);
        Assert.Equal(["C"], player.UpNext.Select(r => r.Title));
        Assert.Equal("Drag a song to reorder. The queue ends after C.", player.UpNextHint);
        Assert.Equal(["Source", "Delivered"], player.Details.Select(g => g.Title));
    }

    [Fact]
    public async Task ASongThatEndsEndsItsSessionAtItsPositionAndTheNextStarts()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        audio.PositionMs = 200_000;
        await player.SongEndedAsync();
        var ended = Assert.Single(Ended);
        Assert.Contains(Session(songs[0].Id).ToString(), ended.Path, StringComparison.Ordinal);
        Assert.Equal("?positionMs=200000", ended.Query);
        Assert.Equal(songs[1].Id, Started.Last().Json.GetProperty("itemId").GetGuid());
        Assert.Equal("B", player.Title);
        Assert.True(audio.Playing);
    }

    [Fact]
    public async Task TheLastSongEndingStopsAndEmptiesTheQueue()
    {
        await player.PlayAsync(songs, 2, "In Rainbows");
        await player.SongEndedAsync();
        Assert.False(player.HasSong);
        Assert.Equal("", player.Title);
        Assert.True(audio.Stopped);
        Assert.Single(Ended);
    }

    [Fact]
    public async Task RepeatOnePlaysTheSongAgainWhenItEnds()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        player.CycleRepeat();
        player.CycleRepeat();
        Assert.Equal("Repeat one", player.RepeatLabel);
        await player.SongEndedAsync();
        Assert.Equal([songs[0].Id!.Value, songs[0].Id!.Value], Started.Select(s => s.Json.GetProperty("itemId").GetGuid()));
    }

    [Fact]
    public async Task APauseWhileTheNextSongOpensOpensItPaused()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        var answer = new TaskCompletionSource<HttpResponseMessage>();
        server.OnAsync("POST", "/playback/sessions", _ => answer.Task);
        var ending = player.SongEndedAsync();
        await Until(() => Started.Count() == 2);
        var pausing = player.PauseAsync();
        Assert.False(pausing.IsCompleted);
        answer.SetResult(FakeServer.Answer(201, Stream(Session(songs[1].Id), 0)));
        await ending;
        await pausing;
        Assert.Equal("B", player.Title);
        Assert.False(audio.Playing);
        Assert.False(player.IsPlaying);
        Assert.Equal(2, audio.Loads.Count);
    }

    [Fact]
    public async Task AChosenSongThatCannotPlayAlertsOnceAndLeavesTheSongPlaying()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        refusals[songs[2].Id!.Value] = 409;
        await player.JumpAsync(player.UpNext[1].Id);
        Assert.Equal("“C” can’t be played", player.Alert);
        Assert.Equal("A", player.Title);
        Assert.True(audio.Playing);
        Assert.Empty(Ended);
        player.DismissAlert();
        Assert.Null(player.Alert);
    }

    [Fact]
    public async Task QueuedSongsThatCannotPlayAreSkippedUntilThreeInARowStopPlayback()
    {
        MusicSong[] five = [.. songs, AudioQueueTests.Song("D"), AudioQueueTests.Song("E")];
        await player.PlayAsync(five, 0, "Mix");
        foreach (var song in five[1..4]) refusals[song.Id!.Value] = 409;
        await player.SongEndedAsync();
        Assert.Equal("These songs can’t be played", player.Alert);
        Assert.Equal(4, Started.Count());
        Assert.True(audio.Stopped);
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public async Task AQueuedSongThatCannotPlayIsSkippedSilently()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        refusals[songs[1].Id!.Value] = 404;
        await player.SongEndedAsync();
        Assert.Null(player.Alert);
        Assert.Equal("C", player.Title);
        Assert.True(audio.Playing);
    }

    [Fact]
    public async Task PreviousEarlyInASongGoesBackAndLaterRestartsIt()
    {
        await player.PlayAsync(songs, 1, "In Rainbows");
        audio.Move(3001);
        await player.PreviousAsync();
        Assert.Equal("B", player.Title);
        Assert.Equal(0, audio.PositionMs);
        await player.PreviousAsync();
        Assert.Equal("A", player.Title);
        Assert.Equal(2, Started.Count());
    }

    [Fact]
    public async Task NextAtTheEndStops()
    {
        await player.PlayAsync(songs, 2, "In Rainbows");
        await player.NextAsync();
        Assert.False(player.HasSong);
        Assert.Single(Ended);
    }

    [Fact]
    public async Task APauseReportsThePositionPausedAndTheTenSecondReportStops()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        audio.PositionMs = 42_000;
        await player.TickAsync();
        await player.PauseAsync();
        await player.TickAsync();
        var reports = server.Sent("PUT", "/playback/sessions/{id}/position").Select(s => s.Json).ToList();
        Assert.Equal(2, reports.Count);
        Assert.False(reports[0].GetProperty("paused").GetBoolean());
        Assert.True(reports[1].GetProperty("paused").GetBoolean());
        Assert.Equal(42_000, reports[1].GetProperty("positionMs").GetInt64());
        Assert.Equal("Play", player.PlayPauseLabel);
    }

    [Fact]
    public async Task ResumeAfterTheServerEndedTheSessionStartsANewOneWhereItStood()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        audio.PositionMs = 61_000;
        await player.PauseAsync();
        server.On("PUT", "/playback/sessions/{id}/position", _ => FakeServer.Refusal(404, "not_found"));
        await player.ResumeAsync();
        Assert.Equal(61_000, Started.Last().Json.GetProperty("positionMs").GetInt64());
        Assert.Equal(61_000, audio.Loads[^1].PositionMs);
        Assert.True(audio.Playing);
    }

    [Fact]
    public async Task ResumeOfAnOpenSessionPlaysOn()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        await player.ToggleAsync();
        await player.ToggleAsync();
        Assert.Single(Started);
        Assert.True(audio.Playing);
        Assert.True(player.IsPlaying);
    }

    [Fact]
    public async Task APlayerFailureLoadsTheStreamTheServerRestartsWith()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        var next = Guid.NewGuid();
        server.Json("POST", "/playback/sessions/{id}/events", """{"action":"restart","stream":""" + Stream(next, 12_000) + "}");
        audio.PositionMs = 12_000;
        await player.OutputFailedAsync("decoder error");
        var sent = Assert.Single(server.Sent("POST", "/playback/sessions/{id}/events")).Json;
        Assert.Equal("client_failure", sent.GetProperty("kind").GetString());
        Assert.Equal("decoder error", sent.GetProperty("reason").GetString());
        Assert.Equal(next, player.SessionId);
        Assert.Equal((new Uri($"https://media.example.com/api/v2/streams/{next:N}/0/file"), 12_000L), audio.Loads[^1]);
    }

    [Fact]
    public async Task APlayerFailureWithNoEntryLeftSkipsAQueuedSong()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        await player.SongEndedAsync();
        server.On("POST", "/playback/sessions/{id}/events", _ => FakeServer.Refusal(409, "conflict"));
        await player.OutputFailedAsync("decoder error");
        Assert.Equal("C", player.Title);
        Assert.Null(player.Alert);
    }

    [Fact]
    public async Task StopEndsTheSessionAndEmptiesTheQueue()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        await player.StopAsync();
        Assert.Single(Ended);
        Assert.False(player.HasSong);
        Assert.Empty(player.UpNext);
        Assert.True(audio.Stopped);
    }

    [Fact]
    public async Task TheSystemsStopPausesAndKeepsTheQueue()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        await player.HandleAsync(RemoteButton.Stop);
        Assert.True(player.HasSong);
        Assert.False(audio.Playing);
        Assert.Empty(Ended);
    }

    [Fact]
    public async Task ShuffleKeepsTheSongPlayingAndRepeatCarriesToTheNextQueue()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        player.ToggleShuffle();
        Assert.True(player.Shuffled);
        Assert.Equal(["C", "B"], player.UpNext.Select(r => r.Title));
        player.CycleRepeat();
        await player.PlayAsync(songs, 0, "Other");
        Assert.Equal(RepeatMode.All, player.Repeat);
        Assert.False(player.Shuffled);
        Assert.Null(player.UpNextHint);
    }

    [Fact]
    public async Task TheClockFollowsThePlayersPositionAndNeverPassesTheLength()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        audio.Move(83_400);
        Assert.Equal("1:23", player.PositionText);
        Assert.Equal("3:20", player.DurationText);
        Assert.Equal("-1:56", player.RemainingText);
        audio.Move(250_000);
        Assert.Equal(200, player.Position);
        Assert.Equal(1, player.Fraction);
    }

    [Fact]
    public async Task UpNextEditsShowAtOnce()
    {
        await player.PlayAsync(songs, 0, "In Rainbows");
        player.MoveUpNext(1, 0);
        Assert.Equal(["C", "B"], player.UpNext.Select(r => r.Title));
        Assert.Equal(["1", "2"], player.UpNext.Select(r => r.Number));
        player.RemoveFromUpNext(player.UpNext[0].Id);
        Assert.Equal(["B"], player.UpNext.Select(r => r.Title));
        player.ClearUpNext();
        Assert.Empty(player.UpNext);
    }

    [Fact]
    public async Task SongChangesAreToldUntilTheFollowIsDisposed()
    {
        var told = 0;
        using (player.OnSongChanged(() => told++))
            await player.PlayAsync(songs, 0, "In Rainbows");
        Assert.True(told > 0);
        var before = told;
        await player.NextAsync();
        Assert.Equal(before, told);
    }

    [Fact]
    public void EachSignInHasItsPlayer()
    {
        Assert.Same(player, MusicPlayer.For(signedIn));
        player.Dispose();
        Assert.Throws<InvalidOperationException>(() => MusicPlayer.For(signedIn));
    }

    [Fact]
    public void TheMusicAndTheVideoPlayerKeepOneVolume()
    {
        var rig = new MusicRig();
        Assert.Equal(1, rig.Player.Volume);
        rig.Player.Volume = 0.4;
        Assert.Equal(0.4, rig.Audio.Volume);
        var video = new PlayerViewModel(rig.SignedIn, new PlayerRoute(new PlayRequest(MusicRig.Id(1))));
        Assert.Equal(0.4, video.Volume);
        video.Attach(new FakePlayer(), new DeviceFacts(ClientName.Windows, 1920, 1080));
        video.Volume = 0.7;
        Assert.Equal(0.7, rig.Player.Volume);
        Assert.Equal(0.7, rig.Audio.Volume);
        var audio = new FakeAudio();
        var next = new MusicPlayer(rig.SignedIn, audio, _ => Task.FromResult(new CapabilitySnapshot()));
        Assert.Equal(0.7, next.Volume);
        Assert.Equal(0.7, audio.Volume);
        next.Volume = 0;
        var silent = new FakeAudio();
        _ = new MusicPlayer(rig.SignedIn, silent, _ => Task.FromResult(new CapabilitySnapshot()));
        Assert.Equal(0, silent.Volume);
    }
}
