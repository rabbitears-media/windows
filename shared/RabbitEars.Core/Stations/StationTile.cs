using RabbitEars.Api.Models;

namespace RabbitEars.Core.Stations;

/// <summary>
/// A station's tile. Card.Subtitle holds the caption's lines, "\n" between them; Card.Artwork is the
/// station's own image, else what is on, else what is next, and null where the page draws the
/// station's identity from its name. Card.Route is the station's page.
/// </summary>
public sealed record StationTile(Guid Id, Card Card, bool IsSmart, bool IsMusic)
{
    /// <summary>How far through the program on, 0 to 1, where the tile draws it (Home's On now); null draws none.</summary>
    public double? Progress { get; init; }

    // The container's screen-reader name comes from ToString.
    public override string ToString() => Card.ToString();

    /// <summary>Null for a station without an id, a name or a kind this client knows.</summary>
    public static StationTile? Of(Station station, TimeZoneInfo zone, DateTimeOffset now)
    {
        if (station.Id is not { } id || station.Name is not { } name || station.Kind is not { } kind || station.OnAir is not { } onAir)
            return null;
        var card = new Card(
            id.ToString(), name, string.Join('\n', StationText.Lines(onAir, kind, zone, now)), Artwork(station),
            kind == PlaylistKind.Music ? CardShape.Square : CardShape.Landscape, Format.WatchSteps.Watched, new StationRoute(id));
        return new StationTile(id, card, station.Smart == true, kind == PlaylistKind.Music);
    }

    internal static string? Artwork(Station station)
    {
        if (!string.IsNullOrEmpty(station.ImageUrl)) return station.ImageUrl;
        var program = station.OnAir?.Now ?? station.OnAir?.Next;
        var url = program?.Song?.PosterUrl ?? program?.Video?.PosterUrl ?? program?.Item?.BackdropUrl ?? program?.Item?.PosterUrl;
        return string.IsNullOrEmpty(url) ? null : url;
    }
}
