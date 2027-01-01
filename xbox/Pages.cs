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
        [typeof(PlayerRoute)] = typeof(PlayerPage),
        [typeof(StationPlayerRoute)] = typeof(StationPlayerPage),
        [typeof(MusicRoute)] = typeof(MusicPage),
        [typeof(ArtistRoute)] = typeof(ArtistPage),
        [typeof(AlbumRoute)] = typeof(AlbumPage),
        [typeof(NowPlayingRoute)] = typeof(NowPlayingPage),
        [typeof(YouTubeRoute)] = typeof(YouTubePage),
        [typeof(ChannelRoute)] = typeof(ChannelPage),
        [typeof(VideoRoute)] = typeof(VideoPage),
        [typeof(HouseholdSettingsRoute)] = typeof(HouseholdSettingsPage),
        [typeof(RequestsRoute)] = typeof(RequestsPage),
        [typeof(MyRequestsRoute)] = typeof(MyRequestsPage),
        [typeof(RequestTitleRoute)] = typeof(RequestTitlePage),
        [typeof(CreditsRoute)] = typeof(CreditsPage),
        [typeof(TroubleshootingRoute)] = typeof(TroubleshootingPage),
        [typeof(WhatsNewRoute)] = typeof(WhatsNewPage),
    };

    public static Type For(Route route) =>
        Map.TryGetValue(route.GetType(), out var page) ? page : throw new NotSupportedException($"No Xbox page for {route}.");
}
