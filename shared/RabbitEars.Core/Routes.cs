using RabbitEars.Api.Models;

namespace RabbitEars.Core;

// Every screen behind sign-in, by what it shows. Both apps map each to a page of their own; a view
// model asks for one through Navigator.Go.

public sealed record HomeRoute : Route;

/// <summary>The titles of every library of a kind: Movies or TV.</summary>
public sealed record LibraryRoute(LibraryKind Kind) : Route;

/// <summary>A movie, show, season or episode, by its item id; the view model tells which.</summary>
public sealed record ItemRoute(Guid ItemId) : Route;

public sealed record PersonRoute(Guid PersonId) : Route;

public sealed record SearchRoute(string? Query = null) : Route;

public sealed record FavoritesRoute : Route;

public sealed record CollectionsRoute : Route;

public sealed record CollectionRoute(Guid CollectionId) : Route;

public sealed record OccasionRoute(Guid OccasionId) : Route;

public sealed record MusicRoute : Route;

public sealed record ArtistRoute(Guid ArtistId) : Route;

public sealed record AlbumRoute(Guid AlbumId) : Route;

/// <summary>The music queue and what plays now; with a music station's id, tunes it in first.</summary>
public sealed record NowPlayingRoute(Guid? StationId = null) : Route;

public sealed record YouTubeRoute : Route;

public sealed record ChannelRoute(Guid ChannelId) : Route;

/// <summary>A YouTube video's page, from which it plays.</summary>
public sealed record VideoRoute(Guid VideoId) : Route;

/// <summary>The stations the profile sees; with a kind, only those of it.</summary>
public sealed record StationsRoute(PlaylistKind? Kind = null) : Route;

public sealed record StationRoute(Guid StationId) : Route;

/// <summary>A new station without an id, else the station to edit; a new one may be made for what <see cref="Adds"/> names, which goes in once it is made; a new one starts as <see cref="Kind"/> unless what it adds names one.</summary>
public sealed record StationEditRoute(Guid? StationId, AddTarget? Adds = null, PlaylistKind? Kind = null) : Route;

/// <summary>The playlists the profile sees; with a kind, only those of it.</summary>
public sealed record PlaylistsRoute(PlaylistKind? Kind = null) : Route;

public sealed record PlaylistRoute(Guid PlaylistId) : Route;

public sealed record SettingsRoute : Route;

/// <summary>The video player, full screen, playing what request names.</summary>
public sealed record PlayerRoute(PlayRequest Request) : Route;

/// <summary>A live station tuned in, full screen.</summary>
public sealed record StationPlayerRoute(Guid StationId) : Route;

/// <summary>
/// What to play, as startPlayback takes it less what the player adds: the profile and the
/// capability snapshot.
/// </summary>
public sealed record PlayRequest(Guid ItemId)
{
    /// <summary>An edition of the item; null plays the default.</summary>
    public Guid? EditionId { get; init; }

    /// <summary>An audio track of the edition's file, picked on details; null plays the file's default and lets the server pick the copy.</summary>
    public Guid? AudioTrackId { get; init; }

    /// <summary>Where to start; null resumes from the profile's watch state, 0 starts over.</summary>
    public long? PositionMs { get; init; }

    /// <summary>The playlist this plays from, with the row of its play order.</summary>
    public Guid? PlaylistId { get; init; }

    public int? Index { get; init; }

    /// <summary>The collection this movie plays in.</summary>
    public Guid? CollectionId { get; init; }

    /// <summary>The items that follow this one, in order, as a shuffle plays them; null lets the server's Up next decide.</summary>
    public IReadOnlyList<Guid>? Queue { get; init; }

    /// <summary>
    /// The show whose run this play moves to the episode: set only where a show's or season's own Play
    /// starts it, and kept for the episodes that follow in that sitting. Never with a playlist,
    /// collection or shuffle.
    /// </summary>
    public Guid? ShowId { get; init; }

    /// <summary>The Watch together this plays in.</summary>
    public Guid? WatchTogetherId { get; init; }
}

/// <summary>Settings' Household: its name and members, and for an adult whose own it is, its offers.</summary>
public sealed record HouseholdSettingsRoute : Route;

/// <summary>Settings' Friends: the adult's friends and friend requests.</summary>
public sealed record FriendsRoute : Route;

/// <summary>Requests' Browse: TMDB's rows of titles to ask for, or what a typed search finds.</summary>
public sealed record RequestsRoute : Route;

/// <summary>Requests' My requests: the titles the profile asked for, newest first.</summary>
public sealed record MyRequestsRoute : Route;

/// <summary>A TMDB title's page in Requests, where a title outside the library is asked for.</summary>
public sealed record RequestTitleRoute(TitleKind Kind, long TmdbId) : Route;

/// <summary>Settings' Credits: the services the server uses.</summary>
public sealed record CreditsRoute : Route;

/// <summary>Settings' Troubleshooting: this device's details, for the server's admin.</summary>
public sealed record TroubleshootingRoute : Route;

/// <summary>Settings' Downloads: the profile's downloads and how they are kept.</summary>
public sealed record DownloadsRoute : Route;

/// <summary>Settings' What's new: the app's own changelog.</summary>
public sealed record WhatsNewRoute : Route;
