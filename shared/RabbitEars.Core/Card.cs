namespace RabbitEars.Core;

public enum CardShape { Poster, Landscape, Square, Circle }

/// <summary>
/// One tile in a row or grid, ready to show: both apps draw every card with one template per shape.
/// Artwork is the server's own URL; the view sizes it (ArtworkUrl.At) to the pixels it draws.
/// WatchStep is 0 to 100 (see WatchSteps); Route is where choosing the card goes.
/// </summary>
public sealed record Card(string Key, string Title, string? Subtitle, string? Artwork, CardShape Shape, int WatchStep, Route Route);
