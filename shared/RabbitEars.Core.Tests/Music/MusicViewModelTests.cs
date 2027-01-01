using RabbitEars.Core.Music;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Playlists;
using static RabbitEars.Core.Tests.Music.MusicRig;

namespace RabbitEars.Core.Tests.Music;

public class MusicViewModelTests
{
    private static async Task<MusicRig> Seeded()
    {
        var rig = new MusicRig();
        await rig.SeedAsync();
        return rig;
    }

    [Fact]
    public async Task AlbumsListNewestAddedFirstFromTheReplicaUnderWhatTheProfilePlayedLast()
    {
        var rig = await Seeded();
        await rig.Write(db =>
        {
            MusicKit.Played(db, 21, plays: 1, lastPlayed: 2000);
            MusicKit.Played(db, 41, plays: 1, lastPlayed: 1000);
            var trip = PlaylistFixtures.SeedList(db, "Road Trip", "music", Profile, items: Id(21));
            db.Execute("UPDATE playlist SET last_played_at = 1500 WHERE id = ?1", trip);
        }, "watch_state", Profile, Id(21));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);

        await vm.AppearAsync();

        Assert.Equal(["Homogenic", "A Moon Shaped Pool", "Demos", "In Rainbows"], vm.Albums.Items.Select(c => c.Title));
        var album = vm.Albums.Items[3];
        Assert.Equal(new Card(Id(1).ToString(), "In Rainbows", "Radiohead", "/api/v2/artwork/local/1.jpg", CardShape.Square, 0, new AlbumRoute(Id(1))), album);
        Assert.Equal("4 albums", vm.Caption);
        Assert.False(vm.Albums.HasMore);
        Assert.Equal(["A Moon Shaped Pool", "Road Trip", "Homogenic"], vm.Recent.Select(c => c.Title));
        Assert.Equal(["Recently added", "Title", "Artist", "Year"], vm.Sort!.Options.Select(o => o.Title));
        Assert.DoesNotContain(rig.Server.Requests, r => r.Path.StartsWith("/music", StringComparison.Ordinal) || r.Path == "/genres");

        vm.OpenCommand.Execute(album);
        Assert.Equal(new AlbumRoute(Id(1)), Assert.Single(rig.Routes));
    }

    [Fact]
    public async Task ChoosingTheSortAgainReversesItAndTheChoiceIsKeptPerProfile()
    {
        var rig = await Seeded();
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await vm.AppearAsync();

        var title = vm.AlbumSort.Options[1];
        vm.AlbumSort.Choose(title);
        await Until(() => vm.Albums.Items[0].Title == "A Moon Shaped Pool");
        Assert.Equal(["A Moon Shaped Pool", "Demos", "Homogenic", "In Rainbows"], vm.Albums.Items.Select(c => c.Title));

        vm.AlbumSort.Choose(title);
        await Until(() => vm.Albums.Items[0].Title == "In Rainbows");
        Assert.Equal(["In Rainbows", "Homogenic", "Demos", "A Moon Shaped Pool"], vm.Albums.Items.Select(c => c.Title));
        Assert.True(vm.AlbumSort.Reversed);

        vm.AlbumSort.SetReversedCommand.Execute(false);
        await Until(() => vm.Albums.Items[0].Title == "A Moon Shaped Pool");
        vm.AlbumSort.SetReversedCommand.Execute(true);
        await Until(() => vm.Albums.Items[0].Title == "In Rainbows");

        var again = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        Assert.Equal(title, again.AlbumSort.Chosen);
        Assert.True(again.AlbumSort.Reversed);
    }

    [Fact]
    public async Task ARecentlyAddedSortReversedListsOldestFirst()
    {
        var rig = await Seeded();
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await vm.AppearAsync();
        vm.AlbumSort.Choose(vm.AlbumSort.Chosen);
        await Until(() => vm.Albums.Items[0].Title == "In Rainbows");
        Assert.Equal(["In Rainbows", "Demos", "A Moon Shaped Pool", "Homogenic"], vm.Albums.Items.Select(c => c.Title));
    }

    [Fact]
    public async Task FiltersNarrowTheListCountItAgainstEveryAlbumAndAreKeptUntilCleared()
    {
        var rig = await Seeded();
        await rig.Write(db => db.Execute("INSERT INTO favorite VALUES (?1, ?2, 1)", Profile, Id(1)), "favorite", Profile, Id(1));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await vm.AppearAsync();
        Assert.Equal("4 albums", vm.Caption);
        Assert.True(vm.Filters.OffersFavorites);
        Assert.True(vm.ArtistFilters.OffersFavorites);
        Assert.Equal(["Any genre", "Electronic", "Rock"], vm.Filters.Choices.Select(c => c.Name));
        Assert.Equal("Filter", vm.Filters.Label);

        vm.Filters.Favorites = true;
        await Until(() => vm.Caption == "1 of 4 albums");
        Assert.Equal(["In Rainbows"], vm.Albums.Items.Select(c => c.Title));
        vm.Filters.Picked = vm.Filters.Choices[1];
        await Until(() => vm.Albums.Items.Count == 0);
        Assert.Equal("Genre: Electronic", vm.Filters.PickLabel);
        Assert.Equal("Filter (2)", vm.Filters.Label);
        vm.Filters.Picked = vm.Filters.Choices[2];
        await Until(() => vm.Albums.Items.Count == 1);

        var again = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await again.AppearAsync();
        Assert.Equal((true, "Genre: Rock", "1 of 4 albums"), (again.Filters.Favorites, again.Filters.PickLabel, again.Caption));

        again.Filters.ClearCommand.Execute(null);
        await Until(() => again.Caption == "4 albums");
        Assert.Equal(("Filter", 4), (again.Filters.Label, again.Albums.Items.Count));
        Assert.Equal("Filter", new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player).Filters.Label);
    }

    [Fact]
    public async Task ATabReadsAPageAtATimeAndIsKept()
    {
        var rig = await Seeded();
        await rig.Write(db =>
        {
            for (var n = 0; n < MusicViewModel.PageSize + 5; n++) MusicKit.Song(db, 1000 + n, $"Song {n:D3}", 1);
        }, "item", Id(1000));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player) { Tab = MusicTab.Artists };
        await vm.AppearAsync();
        Assert.Null(vm.Sort);
        Assert.Equal(new Card(Id(500).ToString(), "Radiohead", "3 albums", "/api/v2/artwork/local/2.jpg", CardShape.Circle, 0, new ArtistRoute(Id(500))), vm.Artists.Items[1]);
        Assert.Equal(["Björk", "Radiohead"], vm.Artists.Items.Select(c => c.Title));
        Assert.Equal("1 album", vm.Artists.Items[0].Subtitle);
        Assert.Equal("2 artists", vm.Caption);
        Assert.Equal(MusicTab.Artists, new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player).Tab);

        vm.Tab = MusicTab.Songs;
        await Until(() => vm.Songs.Items.Count > 0);
        Assert.Equal(MusicViewModel.PageSize, vm.Songs.Items.Count);
        Assert.True(vm.Songs.HasMore);
        await vm.Songs.LoadMoreAsync();
        Assert.Equal(MusicViewModel.PageSize + 11, vm.Songs.Items.Count);
        Assert.False(vm.Songs.HasMore);
        Assert.Equal($"{MusicViewModel.PageSize + 11:N0} songs", vm.Caption);
    }

    [Fact]
    public async Task ASongPlaysWithTheWholeListAsItsQueueAndIsMarkedPlaying()
    {
        var rig = await Seeded();
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player) { Tab = MusicTab.Songs };
        await vm.AppearAsync();
        var first = vm.Songs.Items[0];
        Assert.Equal(new SongRow(Id(11).ToString(), Id(11), "", "15 Step", "Radiohead · In Rainbows", "4:05", "/api/v2/artwork/local/1.jpg", false), first);

        await vm.PlaySongCommand.ExecuteAsync(vm.Songs.Items[1]);

        Assert.Equal([Id(12)], rig.Started);
        Assert.Equal("Playing from Songs", rig.Player.PlayingFrom);
        Assert.Equal(["Burn the Witch", "Creep (demo)", "Hunter", "MK 1"], rig.Player.UpNext.Select(r => r.Title));
        Assert.Equal([false, true], vm.Songs.Items.Take(2).Select(r => r.Playing));
    }

    [Fact]
    public async Task ALibraryChangeRereadsWhatShowsInPlaceAndMovesRecentlyPlayed()
    {
        var rig = await Seeded();
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await vm.AppearAsync();
        var first = vm.Albums.Items[0];

        await rig.Write(db => MusicKit.Played(db, 11, plays: 1, lastPlayed: 5), "watch_state", Profile, Id(11));
        await rig.Write(db => MusicKit.Item(db, 5, "album", "Kid A", 500, 900, year: 2000, added: 50), "item", Id(5));
        await Until(() => vm.Albums.Items.Count == 5 && vm.Caption == "5 albums");
        Assert.Equal(["Kid A", "Homogenic"], vm.Albums.Items.Take(2).Select(c => c.Title));
        Assert.Same(first, vm.Albums.Items[1]);
        Assert.Equal(["In Rainbows"], vm.Recent.Select(c => c.Title));
    }

    [Fact]
    public async Task WithTheServerUnreachableAndNoMusicTheScreenIsEmptyAndHasNoError()
    {
        var rig = new MusicRig();
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await vm.AppearAsync();
        Assert.Null(vm.Error);
        Assert.Empty(vm.Albums.Items);
    }

    private static Task Until(Func<bool> done) => MusicPlayerTests.Until(done);
}
