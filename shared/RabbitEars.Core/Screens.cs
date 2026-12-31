using RabbitEars.Core.Browse;
using RabbitEars.Core.Session;

namespace RabbitEars.Core;

/// <summary>The view model of each route's screen, which both apps' pages bind.</summary>
public static class Screens
{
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
        _ => throw new NotSupportedException($"No screen for {route}."),
    };
}
