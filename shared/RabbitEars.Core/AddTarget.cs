using RabbitEars.Api.Models;

namespace RabbitEars.Core;

/// <summary>
/// What Add to playlist and Add to station put in a playlist of <see cref="Kind"/>: an item (a title,
/// an artist, album or song, a channel or video), as <see cref="EditionId"/> when one is chosen, or a
/// movie collection.
/// </summary>
public sealed record AddTarget(PlaylistKind Kind, Guid? ItemId = null, Guid? CollectionId = null, Guid? EditionId = null);
