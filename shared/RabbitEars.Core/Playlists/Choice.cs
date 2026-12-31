namespace RabbitEars.Core.Playlists;

/// <summary>One option of a picker: the value and what it is called.</summary>
public sealed record Choice<T>(T Value, string Label);
