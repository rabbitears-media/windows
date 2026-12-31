using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;

namespace RabbitEars.Core;

/// <summary>The view model of each route's screen, which both apps' pages bind.</summary>
public static class Screens
{
    public static ScreenViewModel Create(Route route, SignedIn signedIn) => route switch
    {
        StationsRoute r => new StationsViewModel(signedIn, r),
        StationRoute r => new StationViewModel(signedIn, r),
        StationEditRoute r => new StationEditViewModel(signedIn, r),
        PlaylistsRoute r => new PlaylistsViewModel(signedIn, r),
        PlaylistRoute r => new PlaylistViewModel(signedIn, r),
        _ => throw new NotSupportedException($"No screen for {route}."),
    };
}
