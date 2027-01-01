using RabbitEars.Api.Models;

namespace RabbitEars.Core.Playlists;

/// <summary>
/// A playlist's tile. Card.Subtitle is the summary ("3 movies · 6h 10m"), then on a second line
/// "Shared by Ann" for one shared with the profile; Card.Artwork is the owner's image, else the
/// poster of its first title; Card.WatchStep is 100, no mark, for music, which is never watched.
/// </summary>
public sealed record PlaylistTile(Guid Id, PlaylistKind Kind, Card Card, bool IsShared, bool IsSmart)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Card.ToString();

    /// <summary>Null for a playlist without an id, a name or a kind this client knows.</summary>
    public static PlaylistTile? Of(Playlist playlist)
    {
        if (playlist.Id is not { } id || playlist.Name is not { } name || playlist.Kind is not { } kind) return null;
        var subtitle = string.Join('\n', new[] { PlaylistText.Summary(playlist), PlaylistText.SharedBy(playlist) }.OfType<string>());
        var art = !string.IsNullOrEmpty(playlist.ImageUrl) ? playlist.ImageUrl : playlist.PosterUrl;
        var shape = kind switch { PlaylistKind.Music => CardShape.Square, PlaylistKind.Youtube => CardShape.Landscape, _ => CardShape.Poster };
        return new PlaylistTile(id, kind, new Card(id.ToString(), name, subtitle, string.IsNullOrEmpty(art) ? null : art, shape,
            kind == PlaylistKind.Music ? Format.WatchSteps.Watched : playlist.WatchStep ?? Format.WatchSteps.Unwatched, new PlaylistRoute(id)),
            playlist.Shared == true, playlist.Smart == true);
    }
}
