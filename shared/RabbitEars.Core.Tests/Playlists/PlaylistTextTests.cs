using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;

namespace RabbitEars.Core.Tests.Playlists;

public class PlaylistTextTests
{
    [Theory]
    [InlineData(PlaylistKind.Movies, 1, 3_600_000, "1 movie · 1h")]
    [InlineData(PlaylistKind.Tv, 12, 28_800_000, "12 episodes · 8h")]
    [InlineData(PlaylistKind.Music, 48, 10_920_000, "48 songs · 3h 2m")]
    [InlineData(PlaylistKind.Youtube, 0, 0, "0 videos · 0m")]
    public void ASummaryCountsAndTimes(PlaylistKind kind, int count, long ms, string expected) =>
        Assert.Equal(expected, PlaylistText.Summary(new Playlist { Kind = kind, ItemCount = count, DurationMs = ms }));

    [Fact]
    public void OnlyAPlaylistSharedWithTheProfileNamesItsOwner()
    {
        Assert.Equal("Shared by Ann", PlaylistText.SharedBy(new Playlist { OwnerName = "Ann" }));
        Assert.Null(PlaylistText.SharedBy(new Playlist()));
    }

    [Fact]
    public void AnEntryIsNamedWithItsEditionAndDescribedByWhatItStandsFor()
    {
        var album = new PlaylistEntry { Kind = PlaylistEntryKind.Album, Album = new MusicAlbum { Title = "Hits", ArtistName = "Ann" }, ItemCount = 12, EditionName = "Deluxe" };
        Assert.Equal(("Hits · Deluxe", "Ann · 12 songs"), (PlaylistText.EntryTitle(album), PlaylistText.EntryDetail(album)));
        var channel = new PlaylistEntry { Kind = PlaylistEntryKind.Channel, Channel = new YouTubeChannel { Title = "Chan" }, ItemCount = 1 };
        Assert.Equal(("Chan", "1 video"), (PlaylistText.EntryTitle(channel), PlaylistText.EntryDetail(channel)));
    }
}
