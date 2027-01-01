using System.Globalization;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Stations;

namespace RabbitEars.Core.Playlists;

/// <summary>The lines under a playlist's name and an entry's title, as the Apple clients say them.</summary>
public static class PlaylistText
{
    /// <summary>"3 movies · 6h 10m", "12 episodes · 8h", "48 songs · 3h 2m".</summary>
    public static string Summary(Playlist playlist)
    {
        var minutes = (int)Math.Min(int.MaxValue, ((playlist.DurationMs ?? 0) + 30_000) / 60_000);
        return Words.Join(Count(playlist), minutes > 0 ? TimeText.Runtime(minutes) : "0m");
    }

    /// <summary>"3 movies", "12 episodes", "48 songs", "1 video".</summary>
    public static string Count(Playlist playlist) => Words.Count(playlist.ItemCount ?? 0, playlist.Kind switch
    {
        PlaylistKind.Movies => "movie",
        PlaylistKind.Tv => "episode",
        PlaylistKind.Music => "song",
        PlaylistKind.Youtube => "video",
        _ => "item",
    });

    /// <summary>"Shared by Ann" for a playlist shared with the profile; null for the profile's own.</summary>
    public static string? SharedBy(Playlist playlist) => string.IsNullOrEmpty(playlist.OwnerName) ? null : $"Shared by {playlist.OwnerName}";

    /// <summary>What the entry is called, followed by its edition when the server names one.</summary>
    public static string EntryTitle(PlaylistEntry entry) => StationText.Named(
        entry.Item is { } item ? Titles.Title(item)
        : entry.Video?.Title ?? entry.Channel?.Title ?? entry.Artist?.Name ?? entry.Album?.Title ?? entry.Song?.Title ?? entry.Collection?.Name ?? "",
        entry.EditionName);

    /// <summary>What the entry stands for: a container counts what it plays now. A show adds its <paramref name="seasons"/>, specials aside, when the caller knows them.</summary>
    public static string EntryDetail(PlaylistEntry entry, int? seasons = null)
    {
        var show = entry.Show is { } s ? Titles.Title(s) : null;
        var count = entry.ItemCount ?? 0;
        var year = entry.Item is { } i ? Titles.Year(i)?.ToString(CultureInfo.InvariantCulture) : null;
        return entry.Kind switch
        {
            PlaylistEntryKind.Movie => Words.Join(TimeText.Duration(entry.DurationMs), year),
            PlaylistEntryKind.Show => Words.Join(TimeText.Runtime(entry.Item?.Metadata?.RuntimeMinutes), seasons is { } n ? Words.Count(n, "season") : null),
            PlaylistEntryKind.Season => Words.Join(
                TimeText.Runtime(entry.Item?.Metadata?.RuntimeMinutes ?? entry.Show?.Metadata?.RuntimeMinutes),
                Words.Count(count, "episode"), year),
            PlaylistEntryKind.Episode or PlaylistEntryKind.Video => Words.Join(TimeText.Duration(entry.DurationMs), show ?? entry.Video?.ChannelTitle),
            PlaylistEntryKind.Artist => Words.Count(count, "song"),
            PlaylistEntryKind.Album => Words.Join(entry.Album?.ArtistName, Words.Count(count, "song")),
            PlaylistEntryKind.Song => Words.Join(entry.Song?.ArtistName, entry.Song?.AlbumTitle),
            PlaylistEntryKind.Collection => Words.Count(count, "movie"),
            PlaylistEntryKind.Channel => Words.Count(count, "video"),
            _ => "",
        };
    }
}
