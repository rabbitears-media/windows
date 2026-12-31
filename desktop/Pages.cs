using RabbitEars.Core;

namespace RabbitEars.Desktop;

/// <summary>The desktop page for each route.</summary>
public static class Pages
{
    private static readonly Dictionary<Type, Type> Map = new()
    {
        [typeof(SettingsRoute)] = typeof(SettingsPage),
        [typeof(HomeRoute)] = typeof(HomePage),
        [typeof(LibraryRoute)] = typeof(LibraryPage),
        [typeof(ItemRoute)] = typeof(ItemPage),
        [typeof(PersonRoute)] = typeof(PersonPage),
        [typeof(SearchRoute)] = typeof(SearchPage),
        [typeof(FavoritesRoute)] = typeof(FavoritesPage),
        [typeof(CollectionsRoute)] = typeof(CollectionsPage),
        [typeof(CollectionRoute)] = typeof(CollectionPage),
        [typeof(OccasionRoute)] = typeof(OccasionPage),
        [typeof(PlaylistsRoute)] = typeof(PlaylistsPage),
        [typeof(PlaylistRoute)] = typeof(PlaylistPage),
        [typeof(StationsRoute)] = typeof(StationsPage),
        [typeof(StationRoute)] = typeof(StationPage),
        [typeof(StationEditRoute)] = typeof(StationEditPage),
    };

    public static Type For(Route route) =>
        Map.TryGetValue(route.GetType(), out var page) ? page : throw new NotSupportedException($"No desktop page for {route}.");
}
