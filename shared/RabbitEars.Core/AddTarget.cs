using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playlists;

namespace RabbitEars.Core;

/// <summary>
/// What Add to playlist and Add to station put in a playlist of <see cref="Kind"/>: an item (a title,
/// an artist, album or song, a channel or video), as <see cref="EditionId"/> when one is chosen; a
/// movie collection; or what another playlist's entries stand for (<see cref="PlaylistId"/>) or a
/// selection's items (<see cref="ItemIds"/>, in order), each title in its default edition and no
/// collection.
/// </summary>
public sealed record AddTarget(PlaylistKind Kind, Guid? ItemId = null, Guid? CollectionId = null, Guid? EditionId = null, Guid? PlaylistId = null, IReadOnlyList<Guid>? ItemIds = null)
{
    /// <summary>What a list's tile or row adds, for its right-click or Menu-button menu: a card's, a song's, an episode's or a playlist entry's; null for any other.</summary>
    public static AddTarget? Of(object? row) => row switch
    {
        Card card => card.Add,
        SongRow song => new(PlaylistKind.Music, song.Id),
        EpisodeRow episode => new(PlaylistKind.Tv, episode.Id),
        EntryRow entry => entry.Add,
        _ => null,
    };

    /// <summary>What the page a route opens shows, where the route alone says its kind; null for a title, which may be a movie or TV.</summary>
    internal static AddTarget? ByRoute(Route route) => route switch
    {
        CollectionRoute r => new(PlaylistKind.Movies, CollectionId: r.CollectionId),
        ArtistRoute r => new(PlaylistKind.Music, r.ArtistId),
        AlbumRoute r => new(PlaylistKind.Music, r.AlbumId),
        ChannelRoute r => new(PlaylistKind.Youtube, r.ChannelId),
        VideoRoute r => new(PlaylistKind.Youtube, r.VideoId),
        _ => null,
    };
}
