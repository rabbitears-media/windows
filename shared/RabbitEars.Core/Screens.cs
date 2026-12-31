using RabbitEars.Core.Session;

namespace RabbitEars.Core;

/// <summary>The view model of each route's screen, which both apps' pages bind.</summary>
public static class Screens
{
    public static ScreenViewModel Create(Route route, SignedIn signedIn) => route switch
    {
        PlayerRoute r => new Playback.PlayerViewModel(signedIn, r),
        StationPlayerRoute r => new Playback.StationPlayerViewModel(signedIn, r),
        _ => throw new NotSupportedException($"No screen for {route}."),
    };
}
