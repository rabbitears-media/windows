using RabbitEars.Api.Models;
using RabbitEars.Core.Music;
using RabbitEars.Core.Server;
using static RabbitEars.Core.Tests.Music.MusicRig;

namespace RabbitEars.Core.Tests.Music;

public class MusicViewModelTests
{
    private static string Recent(string kind, string body) => $$"""{"kind":"{{kind}}","playedAt":"2026-12-30T10:00:00Z",{{body}}}""";

    [Fact]
    public async Task AlbumsListNewestAddedFirstUnderRecentlyPlayedAndAKindNotKnownIsLeftOut()
    {
        var rig = new MusicRig();
        rig.Server.Json("GET", "/music/albums", Page(Album(1, "In Rainbows"), Album(2, "Kid A", year: null)));
        rig.Server.Json("GET", $"/profiles/{Profile}/music/recently-played", Page(
            Recent("album", $"\"album\":{Album(2, "Kid A")}"),
            Recent("playlist", $$"""
                "playlist":{"id":"{{Id(70)}}","name":"Road trip","kind":"music","itemCount":12,"imageUrl":"/api/v2/playlists/a/image"}
                """),
            Recent("hologram", "\"hologram\":{}")));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);

        await vm.AppearAsync();

        Assert.Equal(["limit=200", "offset=0", "sort=added"], Query(Assert.Single(rig.Server.Sent("GET", "/music/albums"))).TrimStart('?').Split('&').Order());
        var album = vm.Albums.Items[0];
        Assert.Equal(new Card(Id(1).ToString(), "In Rainbows", "Radiohead", "/api/v2/artwork/poster/1", CardShape.Square, 0, new AlbumRoute(Id(1))), album);
        Assert.Equal("2 albums", vm.Caption);
        Assert.False(vm.Albums.HasMore);
        Assert.Equal(["Kid A", "Road trip"], vm.Recent.Select(c => c.Title));
        Assert.Equal(new PlaylistRoute(Id(70)), vm.Recent[1].Route);
        Assert.Equal("12 songs", vm.Recent[1].Subtitle);
        Assert.Equal("/api/v2/playlists/a/image", vm.Recent[1].Artwork);
        Assert.Null(vm.Sort!.Options.FirstOrDefault(o => o.Title == "Popular"));
        Assert.Equal(["Recently added", "Title", "Artist", "Year"], vm.Sort.Options.Select(o => o.Title));

        vm.OpenCommand.Execute(album);
        Assert.Equal(new AlbumRoute(Id(1)), Assert.Single(rig.Routes));
    }

    [Fact]
    public async Task ChoosingTheSortAgainReversesItOnlyOnAServerThatTakesAnOrderAndTheChoiceIsKeptPerProfile()
    {
        var rig = new MusicRig(ServerFeatures.ListOrder);
        rig.Server.Json("GET", "/music/albums", Page(Album(1, "In Rainbows")));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await vm.AppearAsync();

        var title = vm.AlbumSort.Options[1];
        vm.AlbumSort.Choose(title);
        await Until(() => rig.Server.Sent("GET", "/music/albums").Count == 2);
        Assert.DoesNotContain("order=", rig.Server.Sent("GET", "/music/albums")[1].Query, StringComparison.Ordinal);
        Assert.Contains("sort=title", rig.Server.Sent("GET", "/music/albums")[1].Query, StringComparison.Ordinal);

        vm.AlbumSort.Choose(title);
        await Until(() => rig.Server.Sent("GET", "/music/albums").Count == 3);
        Assert.Contains("order=desc", rig.Server.Sent("GET", "/music/albums")[2].Query, StringComparison.Ordinal);
        Assert.True(vm.AlbumSort.Reversed);

        var again = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        Assert.Equal(title, again.AlbumSort.Chosen);
        Assert.True(again.AlbumSort.Reversed);

        var plain = new MusicRig();
        plain.Server.Json("GET", "/music/albums", Page(Album(1, "In Rainbows")));
        var old = new MusicViewModel(plain.SignedIn, new MusicRoute(), plain.Player);
        await old.AppearAsync();
        old.AlbumSort.Choose(old.AlbumSort.Chosen);
        Assert.False(old.AlbumSort.Reversed);
        Assert.Single(plain.Server.Sent("GET", "/music/albums"));
    }

    [Fact]
    public async Task ARecentlyAddedSortReversedAsksOldestFirst()
    {
        var rig = new MusicRig(ServerFeatures.ListOrder);
        rig.Server.Json("GET", "/music/albums", Page(Album(1, "In Rainbows")));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await vm.AppearAsync();
        vm.AlbumSort.Choose(vm.AlbumSort.Chosen);
        await Until(() => rig.Server.Sent("GET", "/music/albums").Count == 2);
        Assert.Contains("order=asc", rig.Server.Sent("GET", "/music/albums")[1].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FiltersNarrowTheListAndTheCaptionCountsItOfEveryAlbum()
    {
        var rig = new MusicRig(ServerFeatures.FavoritesFilter);
        rig.Server.Json("GET", "/genres", Page(Genre(800, "Jazz"), Genre(801, "Rock")));
        rig.Server.On("GET", "/music/albums", s => FakeServer.Answer(200, s.Query.Contains("limit=1&", StringComparison.Ordinal) || s.Query.EndsWith("limit=1", StringComparison.Ordinal)
            ? Page([Album(1, "In Rainbows")], 1, 1210)
            : Page([Album(1, "In Rainbows")], null, s.Query.Contains("favorite", StringComparison.Ordinal) ? 38 : 1210)));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await vm.AppearAsync();
        Assert.Equal("1,210 albums", vm.Caption);
        Assert.True(vm.Filters.OffersFavorites);
        Assert.False(vm.ArtistFilters.OffersFavorites);
        Assert.Equal(["Any genre", "Jazz", "Rock"], vm.Filters.Choices.Select(c => c.Name));
        Assert.Contains("kind=album", Assert.Single(rig.Server.Sent("GET", "/genres")).Query, StringComparison.Ordinal);

        vm.Filters.Favorites = true;
        await Until(() => vm.Caption == "38 of 1,210 albums");
        vm.Filters.Picked = vm.Filters.Choices[2];
        await Until(() => rig.Server.Sent("GET", "/music/albums").Any(s => s.Query.Contains($"genreId={Id(801)}", StringComparison.Ordinal)));
        Assert.Equal("Genre: Rock", vm.Filters.PickLabel);
        Assert.Contains("favorite=true", rig.Server.Sent("GET", "/music/albums").Last(s => s.Query.Contains("genreId", StringComparison.Ordinal)).Query, StringComparison.Ordinal);

        var plain = new MusicRig();
        Assert.False(new MusicViewModel(plain.SignedIn, new MusicRoute(), plain.Player).Filters.OffersFavorites);
    }

    [Fact]
    public async Task ATabReadsAPageAtATimeAndIsKept()
    {
        var rig = new MusicRig();
        rig.Server.On("GET", "/music/artists", s => FakeServer.Answer(200, s.Query.Contains("offset=200", StringComparison.Ordinal)
            ? Page([Artist(2, "Björk", albums: 1)], null, 2)
            : Page([Artist(1, "Radiohead")], 200, 2)));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player) { Tab = MusicTab.Artists };
        await vm.AppearAsync();
        Assert.Null(vm.Sort);
        Assert.Equal(new Card(Id(1).ToString(), "Radiohead", "2 albums", "/api/v2/artwork/poster/1", CardShape.Circle, 0, new ArtistRoute(Id(1))), Assert.Single(vm.Artists.Items));
        Assert.True(vm.Artists.HasMore);
        Assert.Equal("2 artists", vm.Caption);

        await vm.Artists.LoadMoreAsync();
        Assert.Equal(["Radiohead", "Björk"], vm.Artists.Items.Select(c => c.Title));
        Assert.Equal("1 album", vm.Artists.Items[1].Subtitle);
        Assert.False(vm.Artists.HasMore);
        Assert.Empty(rig.Server.Sent("GET", "/music/albums"));

        Assert.Equal(MusicTab.Artists, new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player).Tab);
    }

    [Fact]
    public async Task ASongPlaysWithTheWholeListAsItsQueueAndIsMarkedPlaying()
    {
        var rig = new MusicRig();
        rig.Server.On("GET", "/music/songs", s => FakeServer.Answer(200, s.Query.Contains("offset=200", StringComparison.Ordinal)
            ? Page([Song(12, "Reckoner")], null, 2)
            : Page([Song(11, "Nude")], 200, 2)));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player) { Tab = MusicTab.Songs };
        await vm.AppearAsync();
        Assert.Contains("sort=title", rig.Server.Sent("GET", "/music/songs")[0].Query, StringComparison.Ordinal);
        var nude = Assert.Single(vm.Songs.Items);
        Assert.Equal(new SongRow(Id(11).ToString(), Id(11), "", "Nude", "Radiohead · In Rainbows", "4:05", "/api/v2/artwork/poster/1", false), nude);

        await vm.PlaySongCommand.ExecuteAsync(nude);

        Assert.Equal([Id(11)], rig.Started);
        Assert.Equal("Playing from Songs", rig.Player.PlayingFrom);
        Assert.Equal(["Reckoner"], rig.Player.UpNext.Select(r => r.Title));
        Assert.True(vm.Songs.Items[0].Playing);
        Assert.False(vm.Songs.Items[1].Playing);
    }

    [Fact]
    public async Task APlayWhoseSongsCannotBeReadSaysWhyAndPlaysNothing()
    {
        var rig = new MusicRig();
        rig.Server.On("GET", "/music/songs", s => s.Query.Contains("offset=200", StringComparison.Ordinal)
            ? FakeServer.Answer(503)
            : FakeServer.Answer(200, Page([Song(11, "Nude")], 200, 2)));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player) { Tab = MusicTab.Songs };
        await vm.AppearAsync();
        await vm.PlaySongCommand.ExecuteAsync(vm.Songs.Items[0]);
        Assert.Empty(rig.Started);
        Assert.Equal("The server answered 503.", rig.Player.Alert);
    }

    [Fact]
    public async Task ALibraryScanRereadsWhatShowsInPlaceAndANewAlbumPlayedMovesRecentlyPlayed()
    {
        var rig = new MusicRig();
        var calls = 0;
        rig.Server.On("GET", "/music/albums", _ => FakeServer.Answer(200, ++calls == 1 ? Page(Album(1, "In Rainbows")) : Page(Album(1, "In Rainbows"), Album(2, "Kid A"))));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await vm.AppearAsync();
        var first = vm.Albums.Items[0];

        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Library, LibraryId = Id(900) });
        await Until(() => vm.Albums.Items.Count == 2);
        Assert.Same(first, vm.Albums.Items[0]);
        Assert.Equal("2 albums", vm.Caption);

        var recents = rig.Server.Sent("GET", $"/profiles/{Profile}/music/recently-played").Count;
        await rig.Player.PlayAsync([AudioQueueTests.Song("A")], 0, "In Rainbows");
        await Until(() => rig.Server.Sent("GET", $"/profiles/{Profile}/music/recently-played").Count == recents + 1);
    }

    [Fact]
    public async Task AFailedFirstLoadSaysWhy()
    {
        var rig = new MusicRig();
        rig.Server.On("GET", "/music/albums", _ => FakeServer.Refusal(403, "forbidden", "Music is not shared with this profile."));
        var vm = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await vm.AppearAsync();
        Assert.Equal("Music is not shared with this profile.", vm.Error);
        Assert.Equal("", vm.Caption);
    }

    private static Task Until(Func<bool> done) => MusicPlayerTests.Until(done);
}
