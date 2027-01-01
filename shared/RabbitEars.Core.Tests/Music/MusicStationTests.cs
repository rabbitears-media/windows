using System.Globalization;
using RabbitEars.Api.Models;
using RabbitEars.Core.Music;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Playback;
using RabbitEars.Core.Tests.Stations;
using static RabbitEars.Core.Tests.Music.MusicRig;

namespace RabbitEars.Core.Tests.Music;

/// <summary>A music station tuned in to the music player, shown on Now playing.</summary>
public class MusicStationTests
{
    private const string Tune = "/stations/{id}/playback";
    private static readonly DateTimeOffset Start = new(2026, 12, 31, 18, 0, 0, TimeSpan.Zero);
    private static readonly Guid Radio = Id(700);

    private static string At(int minutes) => Start.AddMinutes(minutes).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private static string SongJson(int n, string title) =>
        $$$"""{"id":"{{{Id(n)}}}","title":"{{{title}}}","artistName":"Radiohead","albumTitle":"In Rainbows","albumId":"{{{Id(1)}}}","albumArtistId":"{{{Id(500)}}}","durationMs":240000,"posterUrl":"/art/{{{n}}}"}""";

    private static string Program(int n, string title, int from, int to) =>
        $$$"""{"kind":"song","itemId":"{{{Id(n)}}}","song":{{{SongJson(n, title)}}},"startsAt":"{{{At(from)}}}","endsAt":"{{{At(to)}}}"}""";

    /// <summary>The server's answer to tuning in: the song on now, the songs after it, and the stream of the one on.</summary>
    private static string Tuned(int now = 11, params int[] after)
    {
        var next = Program(after.FirstOrDefault(21), "Next", 1, 5);
        var coming = string.Join(",", after.Select((n, i) => Program(n, $"Song {n}", 1 + 4 * i, 5 + 4 * i)));
        return $$$"""
            {"stream":{{{MusicPlayerTests.Stream(MusicPlayerTests.Session(Id(now)), 60000)}}},
             "onAir":{"status":"on_air","now":{{{Program(now, $"Song {now}", -3, 1)}}},"positionMs":60000,"next":{{{next}}},"upNext":[{{{coming}}}]}}
            """;
    }

    private static Station Live() => new()
    {
        Id = Radio,
        Name = "Radio",
        Kind = PlaylistKind.Music,
        OnAir = new StationOnAir { Status = StationStatus.Between_programs },
    };

    private static MusicRig Rig(ManualTime? time = null)
    {
        var rig = new MusicRig(time ?? new ManualTime(Start));
        rig.Server.On("POST", Tune, _ => FakeServer.Answer(201, Tuned(11, 12, 13)));
        return rig;
    }

    [Fact]
    public async Task TuningInPlaysTheStationsSongAndListsItsUpNextReadOnly()
    {
        var rig = Rig();

        await rig.Player.TuneAsync(Live());

        Assert.True(rig.Server.Sent("POST", Tune)[0].Json.GetProperty("live").GetBoolean());
        Assert.Single(rig.Audio.Loads);
        Assert.True(rig.Audio.Playing);
        var player = rig.Player;
        Assert.True(player.Tuned);
        Assert.True(player.Showing);
        Assert.Equal(("Song 11", "Radiohead", "In Rainbows", "Radiohead · Radio"), (player.Title, player.Artist, player.Album, player.Subtitle));
        Assert.Equal(("/art/11", Id(500), Id(1)), (player.Artwork, player.ArtistId, player.AlbumId));
        Assert.Equal("On Radio", player.PlayingFrom);
        Assert.Equal("On Radio", player.UpNextLine);
        Assert.Equal("Play joins Radio where it is.", player.JoinLine);
        Assert.Equal([("1", "Song 12", "4:00", false), ("2", "Song 13", "4:00", false)], player.UpNext.Select(r => (r.Number, r.Title, r.Length, r.Removable)));
        Assert.Equal("The station sets the order. Songs cannot be skipped, reordered or removed.", player.UpNextHint);
        Assert.Equal("4:00", player.DurationText);
        Assert.Equal("1:00", player.PositionText);
    }

    [Fact]
    public async Task OnlyStopAppliesToAStationAndTheQueueWaitsForIt()
    {
        var rig = Rig();
        var songs = new[] { AudioQueueTests.Song("A"), AudioQueueTests.Song("B"), AudioQueueTests.Song("C") };
        await rig.Player.PlayAsync(songs, 0, "In Rainbows");
        await rig.Player.TuneAsync(Live());
        var asked = rig.Server.Sent("POST", Tune).Count;
        var started = rig.Started.Count();

        await rig.Player.JumpAsync(rig.Player.Queue.UpNext[0].Id);
        rig.Player.RemoveFromUpNext(rig.Player.Queue.UpNext[0].Id);
        rig.Player.ClearUpNext();
        await rig.Player.HandleAsync(RemoteButton.Next);
        await rig.Player.HandleAsync(RemoteButton.Toggle);
        await rig.Player.HandleAsync(RemoteButton.Pause);

        Assert.Equal(2, rig.Player.Queue.UpNext.Count);
        Assert.Equal((asked, started), (rig.Server.Sent("POST", Tune).Count, rig.Started.Count()));
        Assert.True(rig.Player.Tuned);
        Assert.Equal("Song 11", rig.Player.Title);

        await rig.Player.HandleAsync(RemoteButton.Stop);

        Assert.False(rig.Player.Tuned);
        Assert.True(rig.Audio.Stopped);
        Assert.False(rig.Player.IsPlaying);
        Assert.Equal(("A", "Playing from In Rainbows"), (rig.Player.Title, rig.Player.PlayingFrom));
        Assert.Equal(["B", "C"], rig.Player.UpNext.Select(r => r.Title));
        Assert.All(rig.Player.UpNext, r => Assert.True(r.Removable));
    }

    [Fact]
    public async Task StopEndsTheStationAndEmptiesThePlayer()
    {
        var rig = Rig();
        await rig.Player.TuneAsync(Live());

        await rig.Player.StopAsync();

        Assert.False(rig.Player.Tuned);
        Assert.False(rig.Player.Showing);
        Assert.Single(rig.Server.Sent("DELETE", "/playback/sessions/{id}"));
        Assert.True(rig.Audio.Stopped);
    }

    [Fact]
    public async Task PausingAStationLeavesItAsAVideoStartingDoes()
    {
        var rig = Rig();
        await rig.Player.TuneAsync(Live());

        await rig.Player.PauseAsync();

        Assert.False(rig.Player.Tuned);
        Assert.True(rig.Audio.Stopped);
        Assert.Single(rig.Server.Sent("DELETE", "/playback/sessions/{id}"));
    }

    [Fact]
    public async Task PlayingSongsLeavesTheStation()
    {
        var rig = Rig();
        await rig.Player.TuneAsync(Live());

        await rig.Player.PlayAsync([AudioQueueTests.Song("A")], 0, "In Rainbows");

        Assert.False(rig.Player.Tuned);
        Assert.Equal("A", rig.Player.Title);
        Assert.True(rig.Audio.Playing);
    }

    [Fact]
    public async Task TheSongEndingAsksTheStationForWhatIsOnNow()
    {
        var rig = Rig();
        await rig.Player.TuneAsync(Live());
        rig.Server.On("POST", Tune, _ => FakeServer.Answer(201, Tuned(12, 13)));

        rig.Audio.End();

        await Wait.Ticking((ManualTime)rig.SignedIn.Time, () => rig.Player.Title == "Song 12");
        Assert.Equal(2, rig.Server.Sent("POST", Tune).Count);
        Assert.Equal(["Song 13"], rig.Player.UpNext.Select(r => r.Title));
        Assert.Single(rig.Server.Sent("DELETE", "/playback/sessions/{id}"));
    }

    [Fact]
    public async Task TheStationIsAskedAgainWhenTheProgramOnIsOver()
    {
        var time = new ManualTime(Start);
        var rig = Rig(time);
        await rig.Player.TuneAsync(Live());
        rig.Server.On("POST", Tune, _ => FakeServer.Answer(201, Tuned(12, 13)));

        await Wait.Ticking(time, () => rig.Player.Title == "Song 12");

        Assert.Equal(2, rig.Server.Sent("POST", Tune).Count);
    }

    [Fact]
    public async Task OffTheAirTheStationShowsAndPlaysNothingUntilItResumes()
    {
        var time = new ManualTime(Start);
        var rig = Rig(time);
        var resumes = Start.AddMinutes(1);
        rig.Server.On("POST", Tune, _ => FakeServer.Answer(409, $$"""{"code":"off_air","message":"Nothing is on.","resumesAt":"{{At(1)}}"}"""));
        var station = Live();
        station.OnAir = new StationOnAir { Status = StationStatus.Between_programs, Next = new StationProgram { Kind = PlaylistEntryKind.Song, Song = new MusicSong { Title = "Hunter", ArtistName = "Björk" }, StartsAt = resumes } };

        await rig.Player.TuneAsync(station);

        Assert.True(rig.Player.Showing);
        Assert.True(rig.Player.Tuned);
        Assert.False(rig.Player.HasSong);
        Assert.Empty(rig.Audio.Loads);
        Assert.Equal(("Radio", "Up next at 6:01 PM: Hunter · Björk"), (rig.Player.Title, rig.Player.Subtitle));
        Assert.Equal("Up next at 6:01 PM: Hunter · Björk", rig.Player.PlayingFrom);
        rig.Server.On("POST", Tune, _ => FakeServer.Answer(201, Tuned(12, 13)));

        await Wait.Ticking(time, () => rig.Audio.Loads.Count == 1);

        Assert.Equal("Song 12", rig.Player.Title);
    }

    [Fact]
    public async Task ARefusedTuneInAlertsAndLeaves()
    {
        var rig = Rig();
        rig.Server.On("POST", Tune, _ => FakeServer.Refusal(409, "conflict", "Nothing can be tuned in."));

        await rig.Player.TuneAsync(Live());

        Assert.Equal("Nothing can be tuned in.", rig.Player.Alert);
        Assert.False(rig.Player.Tuned);
        Assert.False(rig.Player.Showing);
    }

    [Fact]
    public async Task ASongThePlayerCannotLoadAlertsAndLeavesTheStation()
    {
        var rig = Rig();
        await rig.Player.TuneAsync(Live());
        rig.Server.On("POST", "/playback/sessions/{id}/events", _ => FakeServer.Refusal(409, "conflict"));

        rig.Audio.Fail("bad");

        await MusicPlayerTests.Until(() => !rig.Player.Tuned);
        Assert.Equal("“Song 11” can’t be played", rig.Player.Alert);
    }

    [Fact]
    public async Task ChoosingAMusicStationTunesItInAndShowsNowPlaying()
    {
        var rig = Rig();
        Guid music = default, movies = default;
        await StationKit.WriteAsync(rig.SignedIn, (db, changes) =>
        {
            music = StationKit.Station(db, changes, "Radio", "music");
            movies = StationKit.Station(db, changes, "Marvel");
        });

        Assert.Equal(new NowPlayingRoute(music), StationText.TuneIn(music, music: true));
        Assert.Equal(new StationPlayerRoute(movies), StationText.TuneIn(movies, music: false));
        var vm = new NowPlayingViewModel(rig.SignedIn, new NowPlayingRoute(music), rig.Player);
        await vm.AppearAsync();
        await vm.ReloadAsync();

        Assert.Equal($"/stations/{music}/playback", Assert.Single(rig.Server.Sent("POST", Tune)).Path);
        Assert.True(rig.Player.Tuned);
        Assert.Equal("On Radio", rig.Player.PlayingFrom);
        Assert.Null(vm.Error);
    }

    [Fact]
    public async Task AStationThatIsGoneIsNotAvailable()
    {
        var rig = Rig();
        var vm = new NowPlayingViewModel(rig.SignedIn, new NowPlayingRoute(Id(701)), rig.Player);

        await vm.AppearAsync();

        Assert.Equal("Not available.", vm.Error);
        Assert.Empty(rig.Server.Sent("POST", Tune));
    }

    [Fact]
    public async Task UpNextHeadHoldsTheFirstEightSongsAndFollowsTheQueue()
    {
        var rig = Rig();
        var vm = new NowPlayingViewModel(rig.SignedIn, new NowPlayingRoute(), rig.Player);
        var songs = Enumerable.Range(0, 12).Select(i => AudioQueueTests.Song($"S{i}")).ToArray();

        await rig.Player.PlayAsync(songs, 0, "Mix");

        Assert.Equal(Enumerable.Range(1, 8).Select(i => $"S{i}"), vm.UpNextHead.Select(r => r.Title));
        rig.Player.RemoveFromUpNext(rig.Player.UpNext[0].Id);
        Assert.Equal(Enumerable.Range(2, 8).Select(i => $"S{i}"), vm.UpNextHead.Select(r => r.Title));
        rig.Player.ClearUpNext();
        Assert.Empty(vm.UpNextHead);
    }

    [Fact]
    public async Task TheSongsStarIsReadAndTogglingQueuesThePutAndTheDelete()
    {
        var rig = Rig();
        await rig.SeedAsync();
        var vm = new NowPlayingViewModel(rig.SignedIn, new NowPlayingRoute(), rig.Player);
        await vm.AppearAsync();
        Assert.False(vm.IsFavorite);

        await rig.Player.PlayAsync([new MusicSong { Id = Id(11), Title = "15 Step", AlbumId = Id(1) }], 0, "In Rainbows");
        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        await MusicPlayerTests.Until(() => vm.IsFavorite);
        Assert.Equal("Unfavorite", vm.FavoriteLabel);
        await vm.ToggleFavoriteCommand.ExecuteAsync(null);

        await MusicPlayerTests.Until(() => !vm.IsFavorite);
        Assert.Equal("Favorite", vm.FavoriteLabel);
    }
}
