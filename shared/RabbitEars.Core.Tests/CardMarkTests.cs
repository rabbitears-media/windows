using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Format;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Requests;
using RabbitEars.Core.Stations;
using RabbitEars.Core.YouTube;

namespace RabbitEars.Core.Tests;

public class CardMarkTests
{
    private static readonly Guid A = Guid.Parse("01a2c383-69c0-7334-b203-000000000001");

    [Fact]
    public void OnlyAStartedMovieEpisodeOrVideoDrawsABar()
    {
        bool Bar(ItemKind kind, int step) => Cards.Item(new Item { Id = A, Kind = kind }, step)!.HasBar;
        Assert.Equal([true, true, false, false], new[] { ItemKind.Movie, ItemKind.Episode, ItemKind.Show, ItemKind.Season }.Select(k => Bar(k, 45)));
        Assert.Equal([false, false], new[] { WatchSteps.Unwatched, WatchSteps.Watched }.Select(s => Bar(ItemKind.Movie, s)));
        Assert.True(Cards.WideItem(new Item { Id = A, Kind = ItemKind.Movie }, 45)!.HasBar);
        Assert.True(Cards.Video(new YouTubeVideo { Id = A, WatchStep = 45 }, default)!.HasBar);
        Assert.True(YouTubeCards.Video(new YouTubeVideo { Id = A, WatchStep = 45 }, false, default).HasBar);
        Assert.False(Cards.Collection(new Collection { Id = A, WatchStep = 45 })!.HasBar);
        Assert.False(YouTubeCards.Channel(new YouTubeChannel { Id = A, WatchStep = 45 }).HasBar);
    }

    [Fact]
    public void ACardOfWhatIsNeverWatchedCarriesNoMark()
    {
        Assert.Equal(WatchSteps.Watched, MusicCards.Album(new MusicAlbum { Id = A }).WatchStep);
        Assert.Equal(WatchSteps.Watched, MusicCards.Artist(new MusicArtist { Id = A }).WatchStep);
        Assert.Equal(WatchSteps.Watched, MusicCards.Recent(new MusicRecent { Kind = MusicRecentKind.Playlist, Playlist = new Playlist { Id = A } })!.WatchStep);
        Assert.Equal(WatchSteps.Watched, RequestCards.Of(new DiscoverTitle { Kind = TitleKind.Movie, TmdbId = 1, Title = "Jaws" }, [])!.WatchStep);
        var onAir = new StationOnAir { Status = StationStatus.On_air };
        Assert.Equal(WatchSteps.Watched, StationTile.Of(new Station { Id = A, Name = "Movies", Kind = PlaylistKind.Movies, OnAir = onAir }, TimeZoneInfo.Utc, default)!.Card.WatchStep);
        Assert.Equal(WatchSteps.Watched, PlaylistTile.Of(new Playlist { Id = A, Name = "Mix", Kind = PlaylistKind.Music })!.Card.WatchStep);
    }

    [Fact]
    public void AMoviesPlaylistTileCarriesItsStepAndUnwatchedWithoutOne()
    {
        Assert.Equal(45, PlaylistTile.Of(new Playlist { Id = A, Name = "Set", Kind = PlaylistKind.Movies, WatchStep = 45 })!.Card.WatchStep);
        Assert.Equal(WatchSteps.Unwatched, PlaylistTile.Of(new Playlist { Id = A, Name = "Set", Kind = PlaylistKind.Movies })!.Card.WatchStep);
    }
}
