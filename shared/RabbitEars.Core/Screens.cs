using RabbitEars.Core.Music;
using RabbitEars.Core.Session;
using RabbitEars.Core.YouTube;

namespace RabbitEars.Core;

/// <summary>The view model of each route's screen, which both apps' pages bind.</summary>
public static class Screens
{
    public static ScreenViewModel Create(Route route, SignedIn signedIn) => route switch
    {
        MusicRoute r => new MusicViewModel(signedIn, r, MusicPlayer.For(signedIn)),
        ArtistRoute r => new ArtistViewModel(signedIn, r, MusicPlayer.For(signedIn)),
        AlbumRoute r => new AlbumViewModel(signedIn, r, MusicPlayer.For(signedIn)),
        NowPlayingRoute r => new NowPlayingViewModel(signedIn, r, MusicPlayer.For(signedIn)),
        YouTubeRoute r => new YouTubeViewModel(signedIn, r),
        ChannelRoute r => new ChannelViewModel(signedIn, r),
        _ => throw new NotSupportedException($"No screen for {route}."),
    };
}
