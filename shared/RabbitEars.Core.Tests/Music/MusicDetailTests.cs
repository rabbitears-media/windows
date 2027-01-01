using RabbitEars.Api.Models;
using RabbitEars.Core.Music;
using static RabbitEars.Core.Tests.Music.MusicRig;

namespace RabbitEars.Core.Tests.Music;

public class MusicDetailTests
{
    [Fact]
    public async Task AnArtistShowsItsCountsPopularByRankAndAlbumsByYear()
    {
        var rig = new MusicRig();
        rig.Server.Json("GET", "/music/artists/{id}", Artist(500, "Radiohead", albums: 9, songs: 101));
        rig.Server.Json("GET", "/music/albums", Page(Album(2, "A Moon Shaped Pool", year: 2016), Album(1, "In Rainbows"), Album(3, "Demos", year: null)));
        rig.Server.Json("GET", "/music/songs", Page(Song(11, "Creep"), Song(12, "Karma Police")));
        var vm = new ArtistViewModel(rig.SignedIn, new ArtistRoute(Id(500)), rig.Player);

        await vm.AppearAsync();

        Assert.Equal("Radiohead", vm.Name);
        Assert.Equal("9 albums · 101 songs · Rock", vm.Line);
        Assert.Equal("/api/v2/artwork/poster/500", vm.Artwork);
        Assert.Equal([("1", "Creep"), ("2", "Karma Police")], vm.Popular.Select(r => (r.Number, r.Title)));
        Assert.Contains("sort=popular", rig.Server.Sent("GET", "/music/songs")[0].Query, StringComparison.Ordinal);
        Assert.Contains("limit=5", rig.Server.Sent("GET", "/music/songs")[0].Query, StringComparison.Ordinal);
        Assert.Equal(["2016", "2007", "Radiohead"], vm.Albums.Select(c => c.Subtitle));
        var albums = Assert.Single(rig.Server.Sent("GET", "/music/albums")).Query;
        Assert.Contains($"artistId={Id(500)}", albums, StringComparison.Ordinal);
        Assert.Contains("sort=year", albums, StringComparison.Ordinal);

        await vm.PlaySongCommand.ExecuteAsync(vm.Popular[1]);
        Assert.Equal([Id(12)], rig.Started);
        Assert.Equal("Playing from Radiohead", rig.Player.PlayingFrom);
        Assert.Equal([false, true], vm.Popular.Select(r => r.Playing));
    }

    [Fact]
    public async Task AnArtistsPlayAndShuffleQueueEverySongAlbumByAlbum()
    {
        var rig = new MusicRig();
        rig.Server.Json("GET", "/music/artists/{id}", Artist(500, "Radiohead"));
        rig.Server.Json("GET", "/music/albums", Page());
        rig.Server.On("GET", "/music/songs", s => FakeServer.Answer(200, !s.Query.Contains("sort=released", StringComparison.Ordinal)
            ? Page()
            : s.Query.Contains("offset=200", StringComparison.Ordinal) ? Page([Song(13, "Nude")], null, 3) : Page([Song(11, "Creep"), Song(12, "Lucky")], 200, 3)));
        var vm = new ArtistViewModel(rig.SignedIn, new ArtistRoute(Id(500)), rig.Player);
        await vm.AppearAsync();

        await vm.PlayCommand.ExecuteAsync(null);
        Assert.Equal([Id(11)], rig.Started);
        Assert.Equal(["Lucky", "Nude"], rig.Player.UpNext.Select(r => r.Title));
        Assert.False(rig.Player.Shuffled);

        await vm.ShuffleCommand.ExecuteAsync(null);
        Assert.True(rig.Player.Shuffled);
        Assert.Equal(2, rig.Player.UpNext.Count);
    }

    [Fact]
    public async Task OnlyAScanOfTheArtistsOwnLibraryReloadsIt()
    {
        var rig = new MusicRig();
        rig.Server.Json("GET", "/music/artists/{id}", Artist(500, "Radiohead"));
        rig.Server.Json("GET", "/music/albums", Page());
        rig.Server.Json("GET", "/music/songs", Page());
        var vm = new ArtistViewModel(rig.SignedIn, new ArtistRoute(Id(500)), rig.Player);
        await vm.AppearAsync();

        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Library, LibraryId = Id(901) });
        Assert.Single(rig.Server.Sent("GET", "/music/artists/{id}"));
        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Library, LibraryId = Id(900) });
        await MusicPlayerTests.Until(() => rig.Server.Sent("GET", "/music/artists/{id}").Count == 2);
    }

    [Fact]
    public async Task AnAlbumListsItsSongsByDiscAndTrackAndMoreByItsArtist()
    {
        var rig = new MusicRig();
        rig.Server.Json("GET", "/music/albums/{id}", Album(1, "In Rainbows"));
        rig.Server.Json("GET", "/music/songs", Page(Song(11, "15 Step", disc: 1, track: 1), Song(12, "Bodysnatchers", disc: 1, track: 2), Song(13, "MK 1", disc: 2, track: 1)));
        rig.Server.Json("GET", "/music/albums", Page(Album(2, "A Moon Shaped Pool", year: 2016), Album(1, "In Rainbows")));
        var vm = new AlbumViewModel(rig.SignedIn, new AlbumRoute(Id(1)), rig.Player);

        await vm.AppearAsync();

        Assert.Equal("In Rainbows", vm.Title);
        Assert.Equal("Radiohead", vm.ArtistName);
        Assert.Equal("2007", vm.Year);
        Assert.Equal("10 songs · 42m", vm.Line);
        Assert.True(vm.Lossless);
        Assert.Equal([("1", "Disc 1"), ("2", null), ("1", "Disc 2")], vm.Tracks.Select(r => (r.Number, r.Disc)));
        Assert.Equal($"?albumId={Id(1)}&limit=200&offset=0", MusicRig.Query(rig.Server.Sent("GET", "/music/songs")[0]));
        Assert.Equal("More by Radiohead", vm.MoreTitle);
        Assert.Equal(["A Moon Shaped Pool"], vm.MoreByArtist.Select(c => c.Title));

        await vm.PlaySongCommand.ExecuteAsync(vm.Tracks[1]);
        Assert.Equal([Id(12)], rig.Started);
        Assert.Equal("Playing from In Rainbows", rig.Player.PlayingFrom);
        Assert.Equal([false, true, false], vm.Tracks.Select(r => r.Playing));

        vm.OpenArtistCommand.Execute(null);
        Assert.Equal(new ArtistRoute(Id(500)), Assert.Single(rig.Routes));
    }

    [Fact]
    public async Task OneDiscGoesUnheadedAndATrackWithoutANumberTakesItsPlace()
    {
        var rig = new MusicRig();
        rig.Server.Json("GET", "/music/albums/{id}", Album(1, "In Rainbows"));
        rig.Server.Json("GET", "/music/songs", Page(Song(11, "15 Step", track: 1), Song(12, "Bodysnatchers")));
        rig.Server.Json("GET", "/music/albums", Page());
        var vm = new AlbumViewModel(rig.SignedIn, new AlbumRoute(Id(1)), rig.Player);
        await vm.AppearAsync();
        Assert.Equal([("1", null), ("2", null)], vm.Tracks.Select(r => (r.Number, r.Disc)));

        await vm.ShuffleCommand.ExecuteAsync(null);
        Assert.True(rig.Player.Shuffled);
    }

    [Fact]
    public async Task AnAlbumNotFoundSaysWhy()
    {
        var rig = new MusicRig();
        rig.Server.On("GET", "/music/albums/{id}", _ => FakeServer.Refusal(404, "not_found", "Album not found."));
        rig.Server.Json("GET", "/music/songs", Page());
        var vm = new AlbumViewModel(rig.SignedIn, new AlbumRoute(Id(1)), rig.Player);
        await vm.AppearAsync();
        Assert.Equal("Album not found.", vm.Error);
        Assert.Empty(rig.Server.Sent("GET", "/music/albums"));
    }

    [Fact]
    public void EachMusicRouteHasItsScreenOnTheSignInsPlayer()
    {
        var rig = new MusicRig();
        Assert.IsType<MusicViewModel>(Screens.Create(new MusicRoute(), rig.SignedIn));
        Assert.IsType<ArtistViewModel>(Screens.Create(new ArtistRoute(Id(1)), rig.SignedIn));
        Assert.IsType<AlbumViewModel>(Screens.Create(new AlbumRoute(Id(1)), rig.SignedIn));
        Assert.Same(rig.Player, Assert.IsType<NowPlayingViewModel>(Screens.Create(new NowPlayingRoute(), rig.SignedIn)).Player);
    }

    [Fact]
    public async Task NowPlayingOpensTheSongsArtistAndAlbum()
    {
        var rig = new MusicRig();
        var vm = new NowPlayingViewModel(rig.SignedIn, new NowPlayingRoute(), rig.Player);
        await vm.AppearAsync();
        vm.OpenAlbumCommand.Execute(null);
        Assert.Empty(rig.Routes);

        var song = AudioQueueTests.Song("A");
        await rig.Player.PlayAsync([song], 0, "In Rainbows");
        vm.OpenArtistCommand.Execute(null);
        vm.OpenAlbumCommand.Execute(null);
        Assert.Equal([new ArtistRoute(song.AlbumArtistId!.Value), new AlbumRoute(song.AlbumId!.Value)], rig.Routes);
        Assert.Same(rig.Player, vm.Player);
    }

    [Fact]
    public async Task TheArtTurnsToTheFileDetailsOnlyWhileTheSongHasThem()
    {
        var rig = new MusicRig();
        var vm = new NowPlayingViewModel(rig.SignedIn, new NowPlayingRoute(), rig.Player);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        await vm.AppearAsync();
        vm.ToggleDetailsCommand.Execute(null);
        Assert.False(vm.OffersDetails);
        Assert.False(vm.ShowsDetails);

        await rig.Player.PlayAsync([AudioQueueTests.Song("A")], 0, "In Rainbows");
        Assert.True(vm.OffersDetails);
        Assert.False(vm.ShowsDetails);
        Assert.Contains(nameof(vm.OffersDetails), changed);
        vm.ToggleDetailsCommand.Execute(null);
        Assert.True(vm.ShowsDetails);
        Assert.Contains(nameof(vm.ShowsDetails), changed);

        await rig.Player.StopAsync();
        Assert.False(vm.OffersDetails);
        Assert.False(vm.ShowsDetails);
        await rig.Player.PlayAsync([AudioQueueTests.Song("B")], 0, "In Rainbows");
        Assert.True(vm.ShowsDetails);
        vm.ToggleDetailsCommand.Execute(null);
        Assert.False(vm.ShowsDetails);
    }
}
