using RabbitEars.Core;

namespace RabbitEars.Xbox;

/// <summary>The Xbox page for each route.</summary>
public static class Pages
{
    private static readonly Dictionary<Type, Type> Map = new()
    {
        [typeof(SettingsRoute)] = typeof(SettingsPage),
        [typeof(HomeRoute)] = typeof(HomePage),
        [typeof(LibraryRoute)] = typeof(LibraryPage),
        [typeof(ItemRoute)] = typeof(ItemPage),
        [typeof(PersonRoute)] = typeof(PersonPage),
        [typeof(OccasionRoute)] = typeof(OccasionPage),
        [typeof(CollectionsRoute)] = typeof(CollectionsPage),
        [typeof(CollectionRoute)] = typeof(CollectionPage),
        [typeof(FavoritesRoute)] = typeof(FavoritesPage),
        [typeof(SearchRoute)] = typeof(SearchPage),
        [typeof(StationsRoute)] = typeof(StationsPage),
        [typeof(StationRoute)] = typeof(StationPage),
        [typeof(PlaylistsRoute)] = typeof(PlaylistsPage),
        [typeof(PlaylistRoute)] = typeof(PlaylistPage),
    };

    public static Type For(Route route) =>
        Map.TryGetValue(route.GetType(), out var page) ? page : throw new NotSupportedException($"No Xbox page for {route}.");
}
