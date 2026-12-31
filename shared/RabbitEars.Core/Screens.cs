using RabbitEars.Core.Browse;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Stations;

namespace RabbitEars.Core;

/// <summary>The view model of each route's screen, which both apps' pages bind.</summary>
public static class Screens
{
    /// <summary>Settings works with the whole session (sign-out, this device); every other screen with the browsing profile.</summary>
    public static ScreenViewModel Create(Route route, AppSession session) => route is SettingsRoute
        ? new SettingsViewModel(session)
        : Create(route, session.SignedIn ?? throw new InvalidOperationException("No profile is browsing."));

    public static ScreenViewModel Create(Route route, SignedIn signedIn) => route switch
    {
        HomeRoute r => new HomeViewModel(signedIn, r),
        LibraryRoute r => new LibraryViewModel(signedIn, r),
        ItemRoute r => new ItemViewModel(signedIn, r),
        PersonRoute r => new PersonViewModel(signedIn, r),
        SearchRoute r => new SearchViewModel(signedIn, r),
        FavoritesRoute r => new FavoritesViewModel(signedIn, r),
        CollectionsRoute r => new CollectionsViewModel(signedIn, r),
        CollectionRoute r => new CollectionViewModel(signedIn, r),
        OccasionRoute r => new OccasionViewModel(signedIn, r),
        StationsRoute r => new StationsViewModel(signedIn, r),
        StationRoute r => new StationViewModel(signedIn, r),
        StationEditRoute r => new StationEditViewModel(signedIn, r),
        PlaylistsRoute r => new PlaylistsViewModel(signedIn, r),
        PlaylistRoute r => new PlaylistViewModel(signedIn, r),
        _ => throw new NotSupportedException($"No screen for {route}."),
    };
}
