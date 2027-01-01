using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Core.Tests.Music;
using RabbitEars.Core.YouTube;

namespace RabbitEars.Core.Tests;

public class AddTargetTests
{
    private static readonly Guid A = Guid.Parse("01a2c383-69c0-7334-b203-000000000001");
    private static readonly Guid B = Guid.Parse("01a2c383-69c0-7334-b203-000000000002");

    [Fact]
    public void ATitleCardAddsToTheKindOfPlaylistItsKindGoesIn()
    {
        AddTarget? Of(ItemKind kind) => AddTarget.Of(Cards.Item(new Item { Id = A, Kind = kind }));
        Assert.Equal(
            [new(PlaylistKind.Movies, A), new(PlaylistKind.Tv, A), new(PlaylistKind.Tv, A), new AddTarget(PlaylistKind.Tv, A)],
            new[] { ItemKind.Movie, ItemKind.Show, ItemKind.Season, ItemKind.Episode }.Select(Of));
        Assert.Equal(new AddTarget(PlaylistKind.Movies, A), AddTarget.Of(Cards.WideItem(new Item { Id = A, Kind = ItemKind.Movie }, 0)));
    }

    [Fact]
    public void ACardOfACollectionMusicOrYouTubeAddsWhatItOpens()
    {
        Assert.Equal(new AddTarget(PlaylistKind.Movies, CollectionId: A), AddTarget.Of(Cards.Collection(new Collection { Id = A })));
        Assert.Equal(new AddTarget(PlaylistKind.Music, A), AddTarget.Of(MusicCards.Album(new MusicAlbum { Id = A })));
        Assert.Equal(new AddTarget(PlaylistKind.Music, B), AddTarget.Of(MusicCards.Artist(new MusicArtist { Id = B })));
        Assert.Equal(new AddTarget(PlaylistKind.Youtube, A), AddTarget.Of(YouTubeCards.Video(new YouTubeVideo { Id = A }, false, default)));
        Assert.Equal(new AddTarget(PlaylistKind.Youtube, B), AddTarget.Of(YouTubeCards.Channel(new YouTubeChannel { Id = B })));
    }

    [Fact]
    public void APersonStationOrPlaylistCardAddsNothing()
    {
        Assert.Null(AddTarget.Of(Cards.Person(A, "Ada", null)));
        Assert.Null(AddTarget.Of(Cards.Station(new Station { Id = A }, TimeZoneInfo.Utc, default)));
        Assert.Null(AddTarget.Of(MusicCards.Recent(new MusicRecent { Kind = MusicRecentKind.Playlist, Playlist = new Playlist { Id = A } })));
        Assert.Null(AddTarget.Of("a string"));
        Assert.Null(AddTarget.Of(null));
    }

    [Fact]
    public void AnAlbumArtistChannelOrVideoPageAddsWhatItShows()
    {
        var rig = new MusicRig();
        Assert.Equal(new AddTarget(PlaylistKind.Music, A), new AlbumViewModel(rig.SignedIn, new AlbumRoute(A), rig.Player).Adds);
        Assert.Equal(new AddTarget(PlaylistKind.Music, B), new ArtistViewModel(rig.SignedIn, new ArtistRoute(B), rig.Player).Adds);
        Assert.Equal(new AddTarget(PlaylistKind.Youtube, A), new ChannelViewModel(rig.SignedIn, new ChannelRoute(A)).Adds);
        Assert.Equal(new AddTarget(PlaylistKind.Youtube, B), new VideoViewModel(rig.SignedIn, B).Adds);
    }

    [Fact]
    public void ASongRowAddsTheSong()
    {
        Assert.Equal(new AddTarget(PlaylistKind.Music, A), AddTarget.Of(MusicCards.Song(new MusicSong { Id = A, AlbumId = B }, "1", null, null)));
    }

    [Fact]
    public void AnEpisodeRowAddsToTv()
    {
        var row = new EpisodeRow(A, "S1E1", "Pilot", null, "", null, 0, false, new ItemRoute(A), new PlayRequest(A));
        Assert.Equal(new AddTarget(PlaylistKind.Tv, A), AddTarget.Of(row));
    }
}
