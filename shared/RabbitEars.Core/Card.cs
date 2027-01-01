namespace RabbitEars.Core;

public enum CardShape { Poster, Landscape, Square, Circle }

/// <summary>
/// One tile in a row or grid, ready to show: both apps draw every card with one template per shape.
/// Artwork is the server's own URL; the view sizes it (ArtworkUrl.At) to the pixels it draws.
/// WatchStep is 0 to 100 (see WatchSteps); Route is where choosing the card goes.
/// </summary>
public sealed record Card(string Key, string Title, string? Subtitle, string? Artwork, CardShape Shape, int WatchStep, Route Route)
{
    /// <summary>What its menu's Add to playlist and Add to station add: by default what its route opens; null for a card of a person, station or playlist.</summary>
    public AddTarget? Add { get; init; } = AddTarget.ByRoute(Route);

    /// <summary>A label over the tile's corner, as a title's request status in Requests; null for none.</summary>
    public CardBadge? Badge { get; init; }
}

/// <summary>A tile's corner label: its text, and its color as `#RRGGBB`.</summary>
public sealed record CardBadge(string Label, string Color);
