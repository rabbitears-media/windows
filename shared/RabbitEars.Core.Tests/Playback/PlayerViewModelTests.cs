using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Playback;

public class PlayerViewModelTests
{
    private const string Movie = "01a2cbfa-621a-7686-93b6-b5a29a603b35";
    private const string Session = "01a2cbfa-627a-718a-9c21-1f98e9c1799b";
    private const string Again = "01a2cbfa-627a-718a-9c21-1f98e9c179a0";
    private const string FileId = "01a2cbfa-621d-7522-965c-4e69deb1c5d9";
    private const string English = "01a2cbfa-0000-7000-8000-000000000001";
    private const string French = "01a2cbfa-0000-7000-8000-000000000002";
    private const string Sdh = "01a2cbfa-0000-7000-8000-000000000003";
    private const string FrenchSubtitles = "01a2cbfa-0000-7000-8000-000000000004";
    private const string Next = "01a2cbfa-0000-7000-8000-000000000005";
    private const string Playlist = "01a2cbfa-0000-7000-8000-000000000006";
    private static readonly Guid Profile = Guid.Parse("01a2cbfa-61b6-774f-9e0a-6dc75db45d6d");
    private static readonly DateTimeOffset Start = new(2026, 12, 31, 18, 0, 0, TimeSpan.Zero);

    private static readonly string File = $$"""
        {"id":"{{FileId}}","itemId":"{{Movie}}","durationMs":5400000,
         "tracks":[
           {"id":"{{English}}","kind":"audio","streamIndex":1,"language":"eng","channels":6,"isDefault":true},
           {"id":"{{French}}","kind":"audio","streamIndex":2,"language":"fra","channels":2},
           {"id":"{{Sdh}}","kind":"subtitle","streamIndex":3,"language":"eng","title":"SDH"},
           {"id":"{{FrenchSubtitles}}","kind":"subtitle","streamIndex":4,"language":"fra"},
           {"id":"01a2cbfa-0000-7000-8000-000000000007","kind":"subtitle","streamIndex":5,"language":"eng","forced":true}],
         "chapters":[
           {"id":"01a2cbfa-0000-7000-8000-000000000008","position":0,"startMs":0,"title":"Opening"},
           {"id":"01a2cbfa-0000-7000-8000-000000000009","position":1,"startMs":600000,"title":"Lighthouse Keeper"}],
         "segments":[
           {"id":"01a2cbfa-0000-7000-8000-00000000000a","kind":"intro","startMs":0,"endMs":60000},
           {"id":"01a2cbfa-0000-7000-8000-00000000000b","kind":"credits","startMs":5300000,"endMs":5398000}]}
        """;

    private static string Stream(long position = 0, string kind = "hls", string sidecars = "[]", string more = "", string session = Session, string key = "k1") => $$"""
        {"sessionId":"{{session}}","mediaFileId":"{{FileId}}","entry":{"position":0,"verdict":"video_transcode"},
         "streamUrl":"/api/v2/streams/{{key}}/0/{{(kind == "hls" ? "index.m3u8" : "file")}}","streamKey":"{{key}}","streamKind":"{{kind}}","positionMs":{{position}},
         "negotiated":{"bitrate":8000000,"width":1920,"height":1080,"verdict":"video_transcode"},
         "rungs":[{"bitrate":38000000,"width":3840,"height":2160,"verdict":"direct_play"},
                  {"bitrate":8000000,"width":1920,"height":1080,"verdict":"video_transcode"},
                  {"bitrate":3000000,"width":1280,"height":720,"verdict":"video_transcode","blocked":true}],
         "sidecars":{{sidecars}}{{more}}}
        """;

    private static string Update(string action, string stream) => $$"""{"action":"{{action}}","stream":{{stream}}}""";

    private static Me Me(Action<Account>? profile = null)
    {
        var account = new Account { Id = Profile, Autoplay = true };
        profile?.Invoke(account);
        return new Me { ActiveProfileId = Profile, Profiles = [account] };
    }

    private static FakeServer Server(string? stream = null) => new FakeServer()
        .Json("GET", "/items/{id}", Contract.Read("current", "getItem-movie.json"))
        .Json("POST", "/playback/sessions", stream ?? Stream(), 201)
        .Json("GET", "/media-files/{id}", File)
        .On("PUT", "/playback/sessions/{id}/position", _ => FakeServer.Answer(204))
        .On("DELETE", "/playback/sessions/{id}", _ => FakeServer.Answer(204));

    private static async Task<PlayerViewModel> Open(SignedIn signedIn, FakePlayer player, PlayRequest? request = null, DeviceFacts? device = null)
    {
        var vm = new PlayerViewModel(signedIn, new PlayerRoute(request ?? new PlayRequest(Guid.Parse(Movie))));
        vm.Attach(player, device ?? new DeviceFacts(ClientName.Windows, 3840, 2160));
        await vm.AppearAsync();
        return vm;
    }

    private static JsonElement Body(FakeServer server, string method, string path, int index = 0) => server.Sent(method, path)[index].Json;

    [Fact]
    public async Task TheRecordedStartPlaysTheFileFromTheResumePoint()
    {
        var server = Contract.Server("current");
        var player = new FakePlayer();
        var vm = await Open(server.SignIn(Me()), player);
        var sent = Body(server, "POST", "/playback/sessions");
        Assert.False(sent.TryGetProperty("positionMs", out _));
        Assert.Equal(Profile.ToString(), sent.GetProperty("profileId").GetString());
        Assert.Equal(["ts"], sent.GetProperty("snapshot").GetProperty("decoder").GetProperty("segmentFormats").EnumerateArray().Select(e => e.GetString()));
        var source = Assert.Single(player.Opened);
        Assert.Equal("https://media.example.com/api/v2/streams/52b8d7e44f6d8dc7591b8ec0ff00b466/0/file", source.Url.ToString());
        Assert.False(source.Hls);
        Assert.Equal(600000, source.StartMs);
        Assert.Equal("Lantern", vm.Title);
        Assert.Equal("Lantern", source.Title);
        Assert.Equal(PlayerState.Playing, player.State);
    }

    [Fact]
    public async Task StartOverAsksForTheStart()
    {
        var server = Server();
        await Open(server.SignIn(Me()), new FakePlayer(), new PlayRequest(Guid.Parse(Movie)) { PositionMs = 0 });
        Assert.Equal(0, Body(server, "POST", "/playback/sessions").GetProperty("positionMs").GetInt64());
    }

    [Fact]
    public async Task PauseAndPlayReportThePositionButNeverTheZeroBeforeTheResumePoint()
    {
        var server = Server(Stream(position: 600000));
        var player = new FakePlayer();
        await Open(server.SignIn(Me()), player);
        player.Move(0);
        player.Pause();
        await Wait.Until(() => server.Sent("PUT", "/playback/sessions/{id}/position").Count == 1);
        var paused = Body(server, "PUT", "/playback/sessions/{id}/position");
        Assert.Equal(600000, paused.GetProperty("positionMs").GetInt64());
        Assert.True(paused.GetProperty("paused").GetBoolean());
        player.Play();
        await Wait.Until(() => server.Sent("PUT", "/playback/sessions/{id}/position").Count == 2);
        Assert.False(Body(server, "PUT", "/playback/sessions/{id}/position", 1).GetProperty("paused").GetBoolean());
    }

    [Fact]
    public async Task ASeekIsReportedWhereItLands()
    {
        var server = Server();
        var player = new FakePlayer();
        var vm = await Open(server.SignIn(Me()), player);
        player.Move(1000);
        vm.Seek(120.5);
        Assert.Equal([120500L], player.Seeks);
        await Wait.Until(() => server.Sent("PUT", "/playback/sessions/{id}/position").Count == 1);
        Assert.Equal(120500, Body(server, "PUT", "/playback/sessions/{id}/position").GetProperty("positionMs").GetInt64());
    }

    [Fact]
    public async Task ThroughputFollowsThePlayersOwnClockAndCarriesThePosition()
    {
        var time = new ManualTime(Start);
        var server = Server().Json("PUT", "/playback/sessions/{id}/throughput", Update("continue", Stream()));
        var player = new FakePlayer();
        await Open(server.SignIn(Me(), time: time), player);
        player.Move(1000);
        time.Advance(TimeSpan.FromSeconds(9));
        player.Move(10000);
        Assert.Empty(server.Sent("PUT", "/playback/sessions/{id}/throughput"));
        time.Advance(TimeSpan.FromSeconds(1));
        player.Move(11000);
        await Wait.Until(() => server.Sent("PUT", "/playback/sessions/{id}/throughput").Count == 1);
        Assert.Equal(11000, Body(server, "PUT", "/playback/sessions/{id}/throughput").GetProperty("positionMs").GetInt64());

        // Paused, the clock stands still and nothing reports.
        player.Pause();
        time.Advance(TimeSpan.FromMinutes(5));
        player.Move(11000);
        Assert.Single(server.Sent("PUT", "/playback/sessions/{id}/throughput"));
    }

    [Fact]
    public async Task AfterALongPauseASessionTheServerEndedStartsAgainWhereItStood()
    {
        var time = new ManualTime(Start);
        var server = Server(Stream(position: 300000));
        var player = new FakePlayer();
        await Open(server.SignIn(Me(), time: time), player);
        player.Move(300000);
        player.Pause();
        await Wait.Until(() => server.Sent("PUT", "/playback/sessions/{id}/position").Count == 1);
        server.On("PUT", "/playback/sessions/{id}/position", _ => FakeServer.Refusal(404, "not_found"))
            .Json("GET", "/playback/sessions/{id}", $$"""{"id":"{{Session}}","endReason":"idle"}""")
            .Json("POST", "/playback/sessions", Stream(position: 300000, session: Again, key: "k2"), 201);
        time.Advance(TimeSpan.FromMinutes(25));
        player.Play();
        await Wait.Until(() => player.Opened.Count == 2);
        Assert.Equal(300000, Body(server, "POST", "/playback/sessions", 1).GetProperty("positionMs").GetInt64());
        Assert.Contains("/k2/", player.Opened[1].Url.ToString());
        Assert.Equal(PlayerState.Playing, player.State);
    }

    [Fact]
    public async Task AnEntryThePlayerRefusesIsMarkedBadAndTheNextPlays()
    {
        var server = Server().Json("POST", "/playback/sessions/{id}/events", Update("restart", Stream(key: "k2")));
        var player = new FakePlayer();
        await Open(server.SignIn(Me()), player);
        player.Fail("MF_MEDIA_ENGINE_ERR_SRC_NOT_SUPPORTED");
        await Wait.Until(() => player.Opened.Count == 2);
        var sent = Body(server, "POST", "/playback/sessions/{id}/events");
        Assert.Equal("client_failure", sent.GetProperty("kind").GetString());
        Assert.Equal("MF_MEDIA_ENGINE_ERR_SRC_NOT_SUPPORTED", sent.GetProperty("reason").GetString());
        Assert.Contains("/k2/", player.Opened[1].Url.ToString());
    }

    [Theory]
    [InlineData(ClientName.Windows, "This title can’t play on this PC.")]
    [InlineData(ClientName.Xbox, "This title can’t play on this Xbox.")]
    public async Task WithNoEntryLeftThePlayerSaysTheTitleCannotPlayHere(ClientName client, string failure)
    {
        var server = Server().On("POST", "/playback/sessions/{id}/events", _ => FakeServer.Refusal(409, "conflict"));
        var player = new FakePlayer();
        var vm = await Open(server.SignIn(Me()), player, device: new DeviceFacts(client, 1920, 1080));
        player.Fail("decoder");
        await Wait.Until(() => vm.Failure is not null);
        Assert.Equal(failure, vm.Failure);
        Assert.Equal(PlayerState.Paused, player.State);
    }

    [Fact]
    public async Task ARefusedStartSaysTheTitleCannotPlayHere()
    {
        var server = Server().On("POST", "/playback/sessions", _ => FakeServer.Refusal(409, "conflict"));
        var vm = await Open(server.SignIn(Me()), new FakePlayer());
        Assert.Equal("This title can’t play on this PC.", vm.Failure);
        Assert.Null(vm.Error);
    }

    [Fact]
    public async Task TheQualityMenuCapsTheBitrateAndPlaysTheNewStream()
    {
        var server = Server(Stream(more: ""","away":true,"auto":true"""))
            .Json("PUT", "/playback/sessions/{id}/network", Update("restart", Stream(position: 42000, key: "k2", more: ""","away":true""")));
        var player = new FakePlayer();
        var vm = await Open(server.SignIn(Me()), player);
        Assert.Equal(["Auto", "Original", "1080p", "720p"], vm.QualityOptions.Select(o => o.Name));
        Assert.True(vm.QualityOptions[0].Selected);
        Assert.Equal("Away from home", vm.QualityCaption);
        Assert.Equal("Wi-Fi only", vm.QualityOptions[3].Trailing);
        await vm.SelectQualityCommand.ExecuteAsync(vm.QualityOptions[2]);
        var sent = Body(server, "PUT", "/playback/sessions/{id}/network");
        Assert.False(sent.GetProperty("auto").GetBoolean());
        Assert.Equal(8000000, sent.GetProperty("maxBitrate").GetInt64());
        Assert.Equal(2, player.Opened.Count);
        Assert.Equal(42000, player.Opened[1].StartMs);
        Assert.True(vm.QualityOptions.Single(o => o.Name == "1080p").Selected);
        Assert.Equal(PlayerState.Playing, player.State);
    }

    [Fact]
    public async Task TheSubtitleMenuListsTheFilesTracksAndSendsAPick()
    {
        var frenchSidecar = $$"""[{"trackId":"{{FrenchSubtitles}}","language":"fra","format":"webvtt","url":"/api/v2/streams/k1/0/subtitles/4.vtt"}]""";
        var server = Server().Json("PUT", "/playback/sessions/{id}/tracks", Update("continue", Stream(sidecars: frenchSidecar)));
        var player = new FakePlayer();
        var vm = await Open(server.SignIn(Me()), player);
        await Wait.Until(() => vm.SubtitleOptions.Count == 4);
        Assert.Equal(["Off", "Only for non-English", "English SDH", "French"], vm.SubtitleOptions.Select(o => o.Title));
        Assert.Equal("Includes sound cues", vm.SubtitleOptions[2].Detail);
        Assert.True(vm.SubtitleOptions[1].Selected);
        await vm.SelectSubtitlesCommand.ExecuteAsync(vm.SubtitleOptions[3]);
        Assert.Equal(FrenchSubtitles, Body(server, "PUT", "/playback/sessions/{id}/tracks").GetProperty("subtitleTrackId").GetString());
        Assert.Equal("https://media.example.com/api/v2/streams/k1/0/subtitles/4.vtt", player.Subtitles[^1]?.ToString());
        Assert.True(vm.SubtitleOptions[3].Selected);
    }

    [Fact]
    public async Task ARefusedSubtitlePickPutsTheOneBeforeBack()
    {
        var server = Server().On("PUT", "/playback/sessions/{id}/tracks", _ => FakeServer.Refusal(500, "internal"));
        var vm = await Open(server.SignIn(Me()), new FakePlayer());
        await Wait.Until(() => vm.SubtitleOptions.Count == 4);
        await vm.SelectSubtitlesCommand.ExecuteAsync(vm.SubtitleOptions[0]);
        Assert.True(vm.SubtitleOptions[1].Selected);
        Assert.False(vm.SubtitleOptions[0].Selected);
    }

    [Fact]
    public async Task AFilePlayedWholePlaysTheAudioOfTheProfilesLanguageAndAPickIsSent()
    {
        var server = Server(Stream(kind: "file")).Json("PUT", "/playback/sessions/{id}/tracks", Update("continue", Stream(kind: "file")));
        var player = new FakePlayer();
        var vm = await Open(server.SignIn(Me(p => p.AudioLanguage = "fr")), player);
        await Wait.Until(() => vm.AudioOptions.Count == 2);
        Assert.Equal((1, 2), player.Audio);
        Assert.True(vm.AudioOptions[1].Selected);
        await vm.SelectAudioCommand.ExecuteAsync(vm.AudioOptions[0]);
        Assert.Equal(English, Body(server, "PUT", "/playback/sessions/{id}/tracks").GetProperty("audioTrackId").GetString());
        Assert.Equal((0, 2), player.Audio);
        Assert.True(vm.AudioOptions[0].Selected);
    }

    [Fact]
    public async Task TheAudioPickedOnDetailsIsSentAtTheStartAndPlayedOverTheProfilesLanguage()
    {
        var server = Server(Stream(kind: "file"));
        var player = new FakePlayer();
        var vm = await Open(server.SignIn(Me(p => p.AudioLanguage = "en")), player, new PlayRequest(Guid.Parse(Movie)) { AudioTrackId = Guid.Parse(French) });
        Assert.Equal(French, Body(server, "POST", "/playback/sessions").GetProperty("audioTrackId").GetString());
        await Wait.Until(() => vm.AudioOptions.Count == 2);
        Assert.Equal((1, 2), player.Audio);
        Assert.True(vm.AudioOptions[1].Selected);
    }

    [Fact]
    public async Task WithoutAPickNoAudioIsSent()
    {
        var server = Server();
        await Open(server.SignIn(Me()), new FakePlayer());
        Assert.False(Body(server, "POST", "/playback/sessions").TryGetProperty("audioTrackId", out _));
    }

    [Fact]
    public async Task SkipIntroShowsInTheIntroAndSkipsToItsEnd()
    {
        var server = Server();
        var player = new FakePlayer();
        var vm = await Open(server.SignIn(Me()), player);
        await Wait.Until(() => vm.ChapterRows.Count == 2);
        player.Move(5000);
        Assert.Equal("Skip Intro", vm.SkipLabel);
        vm.SkipSegmentCommand.Execute(null);
        Assert.Equal([60000L], player.Seeks);
        Assert.Null(vm.SkipLabel);
    }

    [Fact]
    public async Task AutoSkipsTheIntroOnceButNotOneTheViewerSeeksInto()
    {
        var server = Server();
        var player = new FakePlayer();
        var vm = await Open(server.SignIn(Me(p => p.IntroSkip = SkipMode.Auto)), player);
        await Wait.Until(() => vm.ChapterRows.Count == 2);
        player.Move(1000);
        Assert.Equal([60000L], player.Seeks);
        vm.Seek(10);
        player.Move(10000);
        Assert.Equal([60000L, 10000L], player.Seeks);
        Assert.Equal("Skip Intro", vm.SkipLabel);
    }

    [Fact]
    public async Task ChaptersFollowThePlayheadAndNextChapterSeeks()
    {
        var player = new FakePlayer();
        var vm = await Open(Server().SignIn(Me()), player);
        await Wait.Until(() => vm.ChapterRows.Count == 2);
        player.Move(90000);
        Assert.Equal("1 · Opening", vm.ChapterLine);
        Assert.Equal("1:30", vm.PositionText);
        Assert.Equal("-1:28:30", vm.RemainingText);
        vm.NextChapterCommand.Execute(null);
        Assert.Equal(600000, player.Seeks[^1]);
        player.Move(600000);
        Assert.Equal("2 · Lighthouse Keeper", vm.ChapterLine);
    }

    [Fact]
    public async Task ChapterStepsMoveByChapterAndTheChevronsKnowWhereTheyCanGo()
    {
        var player = new FakePlayer();
        var vm = await Open(Server().SignIn(Me()), player);
        await Wait.Until(() => vm.ChapterRows.Count == 2);
        player.Move(601_000);
        Assert.True(vm.HasPreviousChapter);
        Assert.False(vm.HasNextChapter);
        vm.PreviousChapterCommand.Execute(null);
        Assert.Equal(0, player.Seeks[^1]);
        player.Move(1_000);
        Assert.False(vm.HasPreviousChapter);
        Assert.True(vm.HasNextChapter);
    }

    [Fact]
    public async Task WithoutChaptersAChapterStepIsThirtySeconds()
    {
        var player = new FakePlayer();
        var server = Server().Json("GET", "/media-files/{id}", $$"""{"id":"{{FileId}}","itemId":"{{Movie}}","durationMs":5400000,"tracks":[],"chapters":[],"segments":[]}""");
        var vm = await Open(server.SignIn(Me()), player);
        await Wait.Until(() => server.Sent("GET", "/media-files/{id}").Count == 1);
        player.Move(90_000);
        vm.NextChapterCommand.Execute(null);
        Assert.Equal(120_000, player.Seeks[^1]);
        player.Move(120_000);
        vm.PreviousChapterCommand.Execute(null);
        Assert.Equal(90_000, player.Seeks[^1]);
    }

    [Fact]
    public async Task TheSystemControlsShowThePosterAndSkipByTheProfilesSeconds()
    {
        var player = new FakePlayer();
        var server = Server().Json("GET", "/items/{id}", $$$"""{"id":"{{{Movie}}}","kind":"movie","posterUrl":"/api/v2/artwork/posters/abc_1.jpg","metadata":{"title":"Lantern"}}""");
        await Open(server.SignIn(Me(p => (p.SkipBackSeconds, p.SkipForwardSeconds) = (5, 30)), [ServerFeatures.ArtworkWidth]), player);
        var source = Assert.Single(player.Opened);
        Assert.Equal("/api/v2/artwork/posters/abc_1.jpg?width=342", source.Artwork);
        Assert.False(source.StopOnly);
        player.Move(600_000);
        player.ControlsSkip(forward: true);
        Assert.Equal(630_000, player.Seeks[^1]);
        player.Move(630_000);
        player.ControlsSkip(forward: false);
        Assert.Equal(625_000, player.Seeks[^1]);
    }

    [Fact]
    public async Task TheClockFollowsTheSeekBarWhileItIsHeld()
    {
        var player = new FakePlayer { DurationMs = 5400000 };
        var vm = await Open(Server().SignIn(Me()), player);
        await Wait.Until(() => vm.ChapterRows.Count == 2);
        player.Move(5_000);
        vm.Scrub(700);
        player.Move(6_000);
        Assert.Equal("11:40", vm.PositionText);
        Assert.Equal("-1:18:20", vm.RemainingText);
        Assert.Equal("2 · Lighthouse Keeper", vm.ChapterLine);
        Assert.Empty(player.Seeks);
        vm.Scrub(null);
        Assert.Equal("0:06", vm.PositionText);
        Assert.Equal("1 · Opening", vm.ChapterLine);
    }

    [Fact]
    public async Task MuteSilencesThePlayerAndKeepsTheVolume()
    {
        var player = new FakePlayer();
        var vm = await Open(Server().SignIn(Me()), player);
        vm.Volume = 0.6;
        vm.ToggleMuteCommand.Execute(null);
        Assert.True(vm.Muted);
        Assert.True(player.Muted);
        Assert.Equal(0.6, player.Volume);
        vm.ToggleMuteCommand.Execute(null);
        Assert.False(player.Muted);
    }

    [Fact]
    public async Task UpAndDownStepTheKeptVolumeByATenthWithinItsRange()
    {
        var signedIn = Server().SignIn(Me());
        var player = new FakePlayer();
        var vm = await Open(signedIn, player);
        vm.StepVolume(louder: true);
        Assert.Equal(1, vm.Volume);
        vm.StepVolume(louder: false);
        vm.StepVolume(louder: false);
        Assert.Equal(0.8, vm.Volume);
        Assert.Equal(0.8, player.Volume);
        vm.Volume = 0.05;
        vm.StepVolume(louder: false);
        Assert.Equal(0, vm.Volume);
        Assert.Equal(0, (await Open(signedIn, new FakePlayer())).Volume);
    }

    [Fact]
    public async Task NextSubtitlesCyclesTheMenuInItsOrder()
    {
        var server = Server().Json("PUT", "/playback/sessions/{id}/tracks", Update("continue", Stream()));
        var vm = await Open(server.SignIn(Me()), new FakePlayer());
        await Wait.Until(() => vm.SubtitleOptions.Count == 4);
        await vm.NextSubtitlesCommand.ExecuteAsync(null);
        Assert.True(vm.SubtitleOptions[2].Selected);
        Assert.Equal(Sdh, Body(server, "PUT", "/playback/sessions/{id}/tracks").GetProperty("subtitleTrackId").GetString());
        await vm.NextSubtitlesCommand.ExecuteAsync(null);
        await vm.NextSubtitlesCommand.ExecuteAsync(null);
        Assert.True(vm.SubtitleOptions[0].Selected);
        await vm.NextSubtitlesCommand.ExecuteAsync(null);
        Assert.True(vm.SubtitleOptions[1].Selected);
    }

    [Theory]
    [InlineData("episode", "Next episode")]
    [InlineData("movie", "Next")]
    public async Task NextIsNamedForWhatFollows(string kind, string label)
    {
        var server = Server().Json("GET", "/profiles/{id}/up-next/{id}", $$"""{"itemId":"{{Next}}","title":"Salt and Ember","kind":"{{kind}}"}""");
        var vm = await Open(server.SignIn(Me()), new FakePlayer());
        Assert.True(vm.HasNext);
        Assert.Equal(label, vm.NextLabel);
    }

    [Fact]
    public async Task PreviewFramesAreTheNearestFrameWithinTheFile()
    {
        var vm = await Open(Server(Stream(more: ""","previews":{"intervalMs":5000,"count":100,"width":320,"height":180,"frameUrl":"/api/v2/streams/k1/0/previews/{n}.jpg","bifUrl":"/b"}""")).SignIn(Me()), new FakePlayer());
        Assert.True(vm.HasPreviews);
        Assert.Equal("https://media.example.com/api/v2/streams/k1/0/previews/2.jpg", vm.PreviewFrame(12.4)?.ToString());
        Assert.Equal("https://media.example.com/api/v2/streams/k1/0/previews/99.jpg", vm.PreviewFrame(100000)?.ToString());
        Assert.Equal("https://media.example.com/api/v2/streams/k1/0/previews/0.jpg", vm.PreviewFrame(-5)?.ToString());
    }

    [Fact]
    public async Task SkippedCreditsAtTheEndEndTheSessionAndUpNextCountsDownToTheNextRow()
    {
        var time = new ManualTime(Start);
        var server = Server()
            .Json("GET", "/profiles/{id}/up-next/{id}", $$"""{"itemId":"{{Next}}","index":4,"title":"Salt and Ember","kind":"movie"}""")
            .Json("GET", "/profiles/{id}/playlists/{id}", $$"""{"id":"{{Playlist}}","name":"MCU Chronological","itemCount":27}""");
        var player = new FakePlayer { DurationMs = 5400000 };
        var request = new PlayRequest(Guid.Parse(Movie)) { PlaylistId = Guid.Parse(Playlist), Index = 3 };
        var vm = await Open(server.SignIn(Me(p => p.CreditsSkip = SkipMode.Button), time: time), player, request);
        Assert.True(vm.HasNext);
        await Wait.Until(() => vm.ChapterRows.Count == 2);
        player.Move(5310000);
        Assert.Equal("Skip Credits", vm.SkipLabel);
        vm.SkipSegmentCommand.Execute(null);
        await Wait.Until(() => vm.ShowsUpNext);
        Assert.Contains("positionMs=5400000", server.Sent("DELETE", "/playback/sessions/{id}")[0].Query);
        Assert.Contains("playlistId=" + Playlist, server.Sent("GET", "/profiles/{id}/up-next/{id}")[^1].Query);
        Assert.Equal("Up next: Salt and Ember", vm.UpNextTitle);
        Assert.Equal("5 of 27 in MCU Chronological", vm.UpNextLine);
        Assert.Equal("Plays in 10s", vm.UpNextCountdown);
        var shown = time.GetUtcNow();
        await Wait.Ticking(time, () => server.Sent("POST", "/playback/sessions").Count == 2);
        Assert.InRange(time.GetUtcNow() - shown, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(11));
        var next = Body(server, "POST", "/playback/sessions", 1);
        Assert.Equal(Next, next.GetProperty("itemId").GetString());
        Assert.Equal(0, next.GetProperty("positionMs").GetInt64());
        Assert.Equal(Playlist, next.GetProperty("playlistId").GetString());
        Assert.Equal(4, next.GetProperty("index").GetInt32());
        Assert.False(vm.ShowsUpNext);
    }

    [Fact]
    public async Task TurningAutoplayOffStopsTheCountdownAndIsSaved()
    {
        var server = Server()
            .Json("GET", "/profiles/{id}/up-next/{id}", $$"""{"itemId":"{{Next}}","title":"Salt and Ember","kind":"movie"}""")
            .Json("PUT", "/profiles/{id}/preferences", $$"""{"id":"{{Profile}}","autoplay":false}""");
        var player = new FakePlayer { DurationMs = 5400000 };
        var signedIn = server.SignIn(Me(), time: new ManualTime(Start));
        var vm = await Open(signedIn, player);
        player.End();
        await Wait.Until(() => vm.UpNextCountdown is not null);
        Assert.Null(vm.UpNextLine);
        await vm.ToggleAutoplayCommand.ExecuteAsync(null);
        Assert.False(vm.Autoplay);
        Assert.Null(vm.UpNextCountdown);
        Assert.False(Body(server, "PUT", "/profiles/{id}/preferences").GetProperty("autoplay").GetBoolean());
        Assert.False(signedIn.Profile.Autoplay);
    }

    [Fact]
    public async Task NextPlaysAShufflesNextItemWithTheRestBehindIt()
    {
        var other = Guid.Parse("01a2cbfa-0000-7000-8000-00000000000c");
        var server = Server();
        var player = new FakePlayer();
        var vm = await Open(server.SignIn(Me()), player, new PlayRequest(Guid.Parse(Movie)) { Queue = [Guid.Parse(Next), other] });
        Assert.True(vm.HasNext);
        Assert.Equal("Next", vm.NextLabel);
        player.Move(700000);
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Contains("positionMs=700000", server.Sent("DELETE", "/playback/sessions/{id}")[0].Query);
        Assert.Equal(Next, Body(server, "POST", "/playback/sessions", 1).GetProperty("itemId").GetString());
        Assert.Equal(2, player.Opened.Count);
        Assert.True(vm.HasNext);
    }

    [Fact]
    public async Task AShufflesUpNextNamesTheTitleButNoPlaceAsApplesDoes()
    {
        var server = Server();
        var player = new FakePlayer { DurationMs = 5400000 };
        var vm = await Open(server.SignIn(Me(), time: new ManualTime(Start)), player, new PlayRequest(Guid.Parse(Movie)) { Queue = [Guid.Parse(Next)] });
        player.End();
        await Wait.Until(() => vm.ShowsUpNext);
        Assert.Equal("Up next: Lantern", vm.UpNextTitle);
        Assert.Null(vm.UpNextLine);
        Assert.Empty(server.Sent("GET", "/profiles/{id}/up-next/{id}"));
    }

    [Fact]
    public async Task AYouTubeVideoIsNamedWithItsChannel()
    {
        var server = Server()
            .On("GET", "/items/{id}", _ => FakeServer.Refusal(404, "not_found"))
            .Json("GET", "/youtube/videos/{id}", $$"""{"id":"{{Movie}}","title":"Building a Canoe","channelTitle":"Woodworks","durationMs":600000}""");
        var vm = await Open(server.SignIn(Me()), new FakePlayer());
        Assert.Equal("Building a Canoe", vm.Title);
        Assert.Equal("Woodworks", vm.Subtitle);
    }

    [Fact]
    public async Task AnotherDevicesSessionIsOfferedAndMoveHerePlaysOnFromItsPosition()
    {
        const string theirs = "01a2cbfa-0000-7000-8000-00000000000d";
        var server = Server()
            .Json("GET", "/playback/sessions", $$"""{"items":[{"id":"{{theirs}}","deviceName":"Kitchen iPad","positionMs":125000,"thisDevice":false}]}""")
            .Json("POST", "/playback/sessions/{id}/move", $$"""{"id":"{{theirs}}","positionMs":130000}""");
        var player = new FakePlayer();
        var vm = await Open(server.SignIn(Me()), player);
        Assert.Equal("Playing on Kitchen iPad at 2:05", vm.HandoffText);
        Assert.Empty(server.Sent("POST", "/playback/sessions"));
        await vm.MoveHereCommand.ExecuteAsync(null);
        Assert.Single(server.Sent("POST", $"/playback/sessions/{theirs}/move"));
        Assert.Equal(130000, Body(server, "POST", "/playback/sessions").GetProperty("positionMs").GetInt64());
        Assert.Null(vm.HandoffText);
        Assert.Single(player.Opened);
    }

    [Fact]
    public async Task StartingOverOffersNoHandoff()
    {
        var server = Server().Json("GET", "/playback/sessions", """{"items":[{"id":"01a2cbfa-0000-7000-8000-00000000000d","deviceName":"Kitchen iPad","positionMs":125000,"thisDevice":false}]}""");
        var vm = await Open(server.SignIn(Me()), new FakePlayer(), new PlayRequest(Guid.Parse(Movie)) { PositionMs = 0 });
        Assert.Null(vm.HandoffText);
        Assert.Empty(server.Sent("GET", "/playback/sessions"));
    }

    [Theory]
    [InlineData("ended", """{"endReason":"admin","endMessage":"Maintenance at noon"}""", "Stopped by the server’s admin: Maintenance at noon")]
    [InlineData("ended", """{"endReason":"admin"}""", "Stopped by the server’s admin.")]
    [InlineData("moved", """{"movedToDeviceName":"Kitchen iPad"}""", "Moved to Kitchen iPad")]
    public async Task ASessionEndedElsewhereClosesThePlayerAndSaysWhy(string change, string session, string notice)
    {
        var server = Server().Json("GET", "/playback/sessions/{id}", session);
        var player = new FakePlayer();
        var signedIn = server.SignIn(Me());
        var backs = 0;
        signedIn.Navigator.BackRequested += () => backs++;
        var vm = await Open(signedIn, player);
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Playback, Change = change, SessionId = Guid.Parse(Session) });
        await Wait.Until(() => vm.Notice is not null);
        Assert.Equal(notice, vm.Notice);
        Assert.Equal(1, backs);
        Assert.True(player.Closed);
        await vm.LeaveAsync();
        Assert.Empty(server.Sent("DELETE", "/playback/sessions/{id}"));
    }

    [Fact]
    public async Task ClosingEndsTheSessionWhereThePlayerStands()
    {
        var server = Server();
        var player = new FakePlayer();
        var signedIn = server.SignIn(Me());
        var backs = 0;
        signedIn.Navigator.BackRequested += () => backs++;
        var vm = await Open(signedIn, player);
        player.Move(700000);
        await vm.CloseCommand.ExecuteAsync(null);
        Assert.Contains("positionMs=700000", Assert.Single(server.Sent("DELETE", "/playback/sessions/{id}")).Query);
        Assert.True(player.Closed);
        Assert.Equal(1, backs);
    }

    [Fact]
    public async Task TheVolumeIsKeptForEveryPlayerOnTheDevice()
    {
        var signedIn = Server().SignIn(Me());
        var vm = await Open(signedIn, new FakePlayer());
        vm.Volume = 0.4;
        var player = new FakePlayer();
        var next = await Open(signedIn, player);
        Assert.Equal(0.4, next.Volume);
        Assert.Equal(0.4, player.Volume);
    }

    [Fact]
    public async Task TheVolumeIsNotSharedAcrossServers()
    {
        var store = new MemoryStore();
        var vm = await Open(Server().SignIn(Me(), store: store), new FakePlayer());
        vm.Volume = 0.4;
        var elsewhere = await Open(Server().SignIn(Me(), store: store, endpoint: new ServerEndpoint(new Uri("https://other.example"))), new FakePlayer());
        Assert.Equal(1, elsewhere.Volume);
    }
}
