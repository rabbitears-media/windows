using RabbitEars.Core.Music;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Music.MusicRig;

namespace RabbitEars.Core.Tests.Music;

public class MusicDetailTests
{
    /// <summary>The songs the server's Popular answers, as listMusicSongs pages them.</summary>
    private static string Popular(params (int Id, string Title)[] songs) =>
        $$"""{"items":[{{string.Join(",", songs.Select(s =>
            $$"""{"id":"{{Id(s.Id)}}","libraryId":"{{Id(900)}}","albumId":"{{Id(1)}}","albumTitle":"In Rainbows","albumArtistId":"{{Id(500)}}","artistId":"{{Id(500)}}","artistName":"Radiohead","title":"{{s.Title}}","durationMs":245000,"lossless":true}"""))}}],"nextOffset":null,"total":{{songs.Length}}}""";

    private static async Task<MusicRig> Seeded(TimeProvider? time = null)
    {
        var rig = time is null ? new MusicRig() : new MusicRig(time);
        await rig.SeedAsync();
        return rig;
    }

    [Fact]
    public async Task AnArtistShowsItsCountsPopularByRankAndAlbumsByYear()
    {
        var rig = await Seeded();
        rig.Server.Json("GET", "/music/songs", Popular((12, "Bodysnatchers"), (11, "15 Step")));
        var vm = new ArtistViewModel(rig.SignedIn, new ArtistRoute(Id(500)), rig.Player);

        await vm.AppearAsync();

        Assert.Equal("Radiohead", vm.Name);
        Assert.Equal("3 albums · 5 songs · Rock", vm.Line);
        Assert.Equal("English rock band.", vm.Overview);
        Assert.Equal("/api/v2/artwork/local/2.jpg", vm.Artwork);
        Assert.Equal([("1", "Bodysnatchers"), ("2", "15 Step")], vm.Popular.Select(r => (r.Number, r.Title)));
        var asked = Assert.Single(rig.Server.Sent("GET", "/music/songs")).Query;
        Assert.Contains("sort=popular", asked, StringComparison.Ordinal);
        Assert.Contains("limit=5", asked, StringComparison.Ordinal);
        Assert.Equal(["2016", "2007", "Radiohead"], vm.Albums.Select(c => c.Subtitle));
        Assert.Equal(["A Moon Shaped Pool", "In Rainbows", "Demos"], vm.Albums.Select(c => c.Title));
        Assert.Empty(rig.Server.Sent("GET", "/music/albums"));
        Assert.Empty(rig.Server.Sent("GET", "/music/artists/{id}"));

        await vm.PlaySongCommand.ExecuteAsync(vm.Popular[1]);
        Assert.Equal([Id(11)], rig.Started);
        Assert.Equal("Playing from Radiohead", rig.Player.PlayingFrom);
        Assert.Equal([false, true], vm.Popular.Select(r => r.Playing));
    }

    [Fact]
    public async Task WithTheServerDownPopularIsTheProfilesMostPlayedOfTheArtist()
    {
        var rig = await Seeded();
        await rig.Write(db =>
        {
            MusicKit.Played(db, 21, plays: 9);
            MusicKit.Played(db, 12, plays: 3);
            MusicKit.Played(db, 41, plays: 50);
        }, "watch_state", Profile, Id(21));
        rig.Server.On("GET", "/music/songs", _ => FakeServer.Answer(503));
        var vm = new ArtistViewModel(rig.SignedIn, new ArtistRoute(Id(500)), rig.Player);

        await vm.AppearAsync();

        Assert.Null(vm.Error);
        Assert.Equal(["Burn the Witch", "Bodysnatchers", "15 Step", "Creep (demo)", "MK 1"], vm.Popular.Select(r => r.Title));
    }

    [Fact]
    public async Task APopularTheServerIsSlowToAnswerIsLeftForTheReplicasAfterTwoSeconds()
    {
        var time = new ManualTime();
        var rig = await Seeded(time);
        rig.Server.OnAsync("GET", "/music/songs", _ => new TaskCompletionSource<HttpResponseMessage>().Task);
        var vm = new ArtistViewModel(rig.SignedIn, new ArtistRoute(Id(500)), rig.Player);

        var appearing = vm.AppearAsync();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.False(appearing.IsCompleted);
        time.Advance(ArtistViewModel.PopularWait);
        await appearing;

        Assert.Equal(5, vm.Popular.Count);
        Assert.Null(vm.Error);
    }

    [Fact]
    public async Task AnArtistsPlayAndShuffleQueueEverySongAlbumByAlbumOldestAlbumFirst()
    {
        var rig = await Seeded();
        rig.Server.Json("GET", "/music/songs", Popular());
        var vm = new ArtistViewModel(rig.SignedIn, new ArtistRoute(Id(500)), rig.Player);
        await vm.AppearAsync();

        await vm.PlayCommand.ExecuteAsync(null);
        Assert.Equal([Id(11)], rig.Started);
        Assert.Equal(["Bodysnatchers", "MK 1", "Burn the Witch", "Creep (demo)"], rig.Player.UpNext.Select(r => r.Title));
        Assert.False(rig.Player.Shuffled);

        await vm.ShuffleCommand.ExecuteAsync(null);
        Assert.True(rig.Player.Shuffled);
        Assert.Equal(4, rig.Player.UpNext.Count);
    }

    [Fact]
    public async Task OnlyALibraryChangeOrAPlayOfTheArtistsSongsReloadsIt()
    {
        var rig = await Seeded();
        rig.Server.Json("GET", "/music/songs", Popular());
        var vm = new ArtistViewModel(rig.SignedIn, new ArtistRoute(Id(500)), rig.Player);
        await vm.AppearAsync();
        Assert.Single(rig.Server.Sent("GET", "/music/songs"));

        await rig.Write(db => MusicKit.Played(db, 41, plays: 1), "watch_state", Profile, Id(41));
        await rig.Write(db => MusicKit.Played(db, 11, position: 5), "watch_state", Profile, Id(11));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Single(rig.Server.Sent("GET", "/music/songs"));

        await rig.Write(db => MusicKit.Played(db, 11, plays: 2), "watch_state", Profile, Id(11));
        await MusicPlayerTests.Until(() => rig.Server.Sent("GET", "/music/songs").Count == 2);

        await rig.Write(db => MusicKit.Item(db, 6, "album", "Pablo Honey", 500, 900, year: 1993), "item", Id(6));
        await MusicPlayerTests.Until(() => rig.Server.Sent("GET", "/music/songs").Count == 3 && vm.Albums.Count == 4);
        Assert.Equal("Pablo Honey", vm.Albums[2].Title);
    }

    [Fact]
    public async Task AnAlbumListsItsSongsByDiscAndTrackAndMoreByItsArtist()
    {
        var rig = await Seeded();
        var vm = new AlbumViewModel(rig.SignedIn, new AlbumRoute(Id(1)), rig.Player);

        await vm.AppearAsync();

        Assert.Equal("In Rainbows", vm.Title);
        Assert.Equal("Radiohead", vm.ArtistName);
        Assert.Equal("2007", vm.Year);
        Assert.Equal("3 songs · 12m", vm.Line);
        Assert.True(vm.Lossless);
        Assert.Equal([("1", "Disc 1"), ("2", null), ("1", "Disc 2")], vm.Tracks.Select(r => (r.Number, r.Disc)));
        Assert.Equal("More by Radiohead", vm.MoreTitle);
        Assert.Equal(["A Moon Shaped Pool", "Demos"], vm.MoreByArtist.Select(c => c.Title));
        Assert.Equal(["2016", "Radiohead"], vm.MoreByArtist.Select(c => c.Subtitle));
        Assert.DoesNotContain(rig.Server.Requests, r => r.Path.StartsWith("/music", StringComparison.Ordinal));

        await vm.PlaySongCommand.ExecuteAsync(vm.Tracks[1]);
        Assert.Equal([Id(12)], rig.Started);
        Assert.Equal("Playing from In Rainbows", rig.Player.PlayingFrom);
        Assert.Equal([false, true, false], vm.Tracks.Select(r => r.Playing));

        vm.OpenArtistCommand.Execute(null);
        Assert.Equal(new ArtistRoute(Id(500)), Assert.Single(rig.Routes));
    }

    [Fact]
    public async Task AnAlbumAndAnArtistStarThroughTheQueueAndTheReplicaFlipsTheirLabels()
    {
        var rig = await Seeded(new ManualTime());
        rig.Server.Json("GET", "/music/songs", Popular());
        var album = new AlbumViewModel(rig.SignedIn, new AlbumRoute(Id(1)), rig.Player);
        var artist = new ArtistViewModel(rig.SignedIn, new ArtistRoute(Id(500)), rig.Player);
        await album.AppearAsync();
        await artist.AppearAsync();
        Assert.Equal((false, "Favorite"), (album.IsFavorite, album.FavoriteLabel));

        await album.ToggleFavoriteCommand.ExecuteAsync(null);
        await MusicPlayerTests.Until(() => album.IsFavorite);
        Assert.Equal("Unfavorite", album.FavoriteLabel);
        Assert.False(artist.IsFavorite);

        await artist.ToggleFavoriteCommand.ExecuteAsync(null);
        await MusicPlayerTests.Until(() => artist.IsFavorite);
        await album.ToggleFavoriteCommand.ExecuteAsync(null);
        await MusicPlayerTests.Until(() => !album.IsFavorite);
        Assert.Equal(["putFavorite", "putFavorite", "deleteFavorite"], Sync.SyncKit.Queued(rig.SignedIn.Sync.Replica.Folder).Select(q => q.Operation));
    }

    [Fact]
    public async Task ASongsStarIsQueuedAndMarksItsRowOnEveryListShowingIt()
    {
        var rig = await Seeded(new ManualTime());
        rig.Server.Json("GET", "/music/songs", Popular((12, "Bodysnatchers")));
        var album = new AlbumViewModel(rig.SignedIn, new AlbumRoute(Id(1)), rig.Player);
        var artist = new ArtistViewModel(rig.SignedIn, new ArtistRoute(Id(500)), rig.Player);
        var songs = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player) { Tab = MusicTab.Songs };
        await album.AppearAsync();
        await artist.AppearAsync();
        await songs.AppearAsync();
        Assert.Equal([false, false, false], album.Tracks.Select(r => r.Favorite));

        await album.StarSongCommand.ExecuteAsync(album.Tracks[1]);

        await MusicPlayerTests.Until(() => album.Tracks[1].Favorite && artist.Popular[0].Favorite && songs.Songs.Items[1].Favorite);
        Assert.Equal([false, true, false], album.Tracks.Select(r => r.Favorite));
        Assert.False(album.IsFavorite || artist.IsFavorite);
        Assert.Single(rig.Server.Sent("GET", "/music/songs"));

        await songs.StarSongCommand.ExecuteAsync(songs.Songs.Items[1]);
        await MusicPlayerTests.Until(() => !album.Tracks[1].Favorite && !artist.Popular[0].Favorite);
        Assert.Equal(["putFavorite", "deleteFavorite"], Sync.SyncKit.Queued(rig.SignedIn.Sync.Replica.Folder).Select(q => q.Operation));
    }

    [Fact]
    public async Task OneDiscGoesUnheadedAndATrackWithoutANumberTakesItsPlace()
    {
        var rig = await Seeded();
        var vm = new AlbumViewModel(rig.SignedIn, new AlbumRoute(Id(3)), rig.Player);
        await vm.AppearAsync();
        Assert.Equal([("1", null)], vm.Tracks.Select(r => (r.Number, r.Disc)));
        Assert.Null(vm.Year);

        await vm.ShuffleCommand.ExecuteAsync(null);
        Assert.True(rig.Player.Shuffled);
    }

    [Fact]
    public async Task AnAlbumNotInTheLibrarySaysWhy()
    {
        var rig = await Seeded();
        var vm = new AlbumViewModel(rig.SignedIn, new AlbumRoute(Id(99)), rig.Player);
        await vm.AppearAsync();
        Assert.Equal("This album isn’t in the library.", vm.Error);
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
