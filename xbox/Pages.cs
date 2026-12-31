using RabbitEars.Core;

namespace RabbitEars.Xbox;

/// <summary>The Xbox page for each route.</summary>
public static class Pages
{
    private static readonly Dictionary<Type, Type> Map = new()
    {
        [typeof(HomeRoute)] = typeof(HomePage),
        [typeof(LibraryRoute)] = typeof(LibraryPage),
        [typeof(ItemRoute)] = typeof(ItemPage),
    };

    public static Type For(Route route) =>
        Map.TryGetValue(route.GetType(), out var page) ? page : throw new NotSupportedException($"No Xbox page for {route}.");
}
