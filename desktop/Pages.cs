using RabbitEars.Core;

namespace RabbitEars.Desktop;

/// <summary>The desktop page for each route.</summary>
public static class Pages
{
    private static readonly Dictionary<Type, Type> Map = new()
    {
        [typeof(HomeRoute)] = typeof(HomePage),
        [typeof(LibraryRoute)] = typeof(LibraryPage),
        [typeof(PlaylistsRoute)] = typeof(PlaylistsPage),
        [typeof(PlaylistRoute)] = typeof(PlaylistPage),
        [typeof(StationsRoute)] = typeof(StationsPage),
        [typeof(StationRoute)] = typeof(StationPage),
        [typeof(StationEditRoute)] = typeof(StationEditPage),
    };

    public static Type For(Route route) =>
        Map.TryGetValue(route.GetType(), out var page) ? page : throw new NotSupportedException($"No desktop page for {route}.");
}
