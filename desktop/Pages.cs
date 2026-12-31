using RabbitEars.Core;

namespace RabbitEars.Desktop;

/// <summary>The desktop page for each route.</summary>
public static class Pages
{
    private static readonly Dictionary<Type, Type> Map = new()
    {
        [typeof(PlayerRoute)] = typeof(PlayerPage),
        [typeof(StationPlayerRoute)] = typeof(StationPlayerPage),
    };

    public static Type For(Route route) =>
        Map.TryGetValue(route.GetType(), out var page) ? page : throw new NotSupportedException($"No desktop page for {route}.");
}
