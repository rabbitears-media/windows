using System.Globalization;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Music;

/// <summary>
/// A song in a list: an album's tracks, an artist's Popular, the Songs tab. Number is its track
/// number or rank ("" for none); Detail is a second line, null for none; Playing marks the song
/// playing now; Disc heads the first track of each disc on an album of more than one.
/// </summary>
public sealed record SongRow(string Key, Guid Id, string Number, string Title, string? Detail, string Length, string? Artwork, bool Playing, string? Disc = null, bool Favorite = false)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Title, Detail]);
}

/// <summary>The cards and rows the music screens show, from the server's models.</summary>
public static class MusicCards
{
    /// <summary>An album's tile: its artist under the title, or caption in its place (an artist's page puts the year there).</summary>
    public static Card Album(MusicAlbum album, string? caption = null) =>
        new(Key(album.Id), album.Title ?? "", caption ?? album.ArtistName, album.PosterUrl, CardShape.Square, WatchSteps.Watched, new AlbumRoute(album.Id!.Value));

    public static Card Artist(MusicArtist artist) =>
        new(Key(artist.Id), artist.Name ?? "", Words.Count(artist.AlbumCount ?? 0, "album"), artist.PosterUrl, CardShape.Circle, WatchSteps.Watched, new ArtistRoute(artist.Id!.Value));

    /// <summary>A Recently played tile: an album, an artist or a music playlist; null for a kind this app does not know.</summary>
    public static Card? Recent(MusicRecent recent) => recent switch
    {
        { Kind: MusicRecentKind.Album, Album: { } album } => Album(album),
        { Kind: MusicRecentKind.Artist, Artist: { } artist } => Artist(artist),
        { Kind: MusicRecentKind.Playlist, Playlist: { } playlist } => new(
            Key(playlist.Id), playlist.Name ?? "", Words.Count(playlist.ItemCount ?? 0, "song"), playlist.ImageUrl ?? playlist.PosterUrl,
            CardShape.Square, WatchSteps.Watched, new PlaylistRoute(playlist.Id!.Value)),
        _ => null,
    };

    public static SongRow Song(MusicSong song, string number, string? detail, Guid? playing, string? disc = null, bool favorite = false) =>
        new(Key(song.Id), song.Id!.Value, number, song.Title ?? "", detail, MusicText.Length(song.DurationMs), song.PosterUrl, song.Id == playing, disc, favorite);

    /// <summary>An album's songs in disc and track order, each disc headed when there is more than one.</summary>
    public static IReadOnlyList<SongRow> Tracks(IReadOnlyList<MusicSong> songs, Guid? playing, IReadOnlySet<Guid> favorites)
    {
        var discs = songs.Select(s => s.DiscNumber ?? 1).Distinct().Count();
        return songs.Select((song, i) =>
        {
            var disc = song.DiscNumber ?? 1;
            var heads = discs > 1 && (i == 0 || (songs[i - 1].DiscNumber ?? 1) != disc);
            return Song(song, Number(song.TrackNumber ?? i + 1), null, playing, heads ? $"Disc {Number(disc)}" : null, favorites.Contains(song.Id!.Value));
        }).ToList();
    }

    /// <summary>Moves the Playing mark to the song playing now, touching only the rows that change.</summary>
    public static void MarkPlaying(IList<SongRow> rows, Guid? playing)
    {
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].Playing != (rows[i].Id == playing)) rows[i] = rows[i] with { Playing = !rows[i].Playing };
    }

    /// <summary>Stars the rows of songs the profile starred, touching only the rows that change.</summary>
    public static void MarkFavorites(IList<SongRow> rows, IReadOnlySet<Guid> favorites)
    {
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].Favorite != favorites.Contains(rows[i].Id)) rows[i] = rows[i] with { Favorite = !rows[i].Favorite };
    }

    internal static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Key(Guid? id) => id!.Value.ToString();
}
