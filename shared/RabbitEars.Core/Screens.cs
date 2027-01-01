using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Requests;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Stations;
using RabbitEars.Core.YouTube;

namespace RabbitEars.Core;

/// <summary>The view model of each route's screen, which both apps' pages bind.</summary>
public static class Screens
{
    /// <summary>Settings and some of its pages work with the whole session (sign-out, this device); every other screen with the browsing profile.</summary>
    public static ScreenViewModel Create(Route route, AppSession session) => route switch
    {
        SettingsRoute => new SettingsViewModel(session),
        HouseholdSettingsRoute => new HouseholdSettingsViewModel(session),
        TroubleshootingRoute => new TroubleshootingViewModel(session),
        WhatsNewRoute => new WhatsNewViewModel(session.Client),
        CreditsRoute => new CreditsViewModel(session.SignedIn ?? throw new InvalidOperationException("No profile is browsing."), session.Client),
        _ => Create(route, session.SignedIn ?? throw new InvalidOperationException("No profile is browsing.")),
    };

    public static ScreenViewModel Create(Route route, SignedIn signedIn) => route switch
    {
        HomeRoute r => new HomeViewModel(signedIn, r),
        LibraryRoute r => new LibraryViewModel(signedIn, r),
        DownloadsRoute => new DownloadsViewModel(signedIn),
        ItemRoute r => new ItemViewModel(signedIn, r),
        PersonRoute r => new PersonViewModel(signedIn, r),
        SearchRoute r => Search(signedIn, r),
        FavoritesRoute r => new FavoritesViewModel(signedIn, r),
        CollectionsRoute r => new CollectionsViewModel(signedIn, r),
        CollectionRoute r => new CollectionViewModel(signedIn, r),
        OccasionRoute r => new OccasionViewModel(signedIn, r),
        StationsRoute r => new StationsViewModel(signedIn, r),
        StationRoute r => new StationViewModel(signedIn, r),
        StationEditRoute r => new StationEditViewModel(signedIn, r),
        PlaylistsRoute r => new PlaylistsViewModel(signedIn, r),
        PlaylistRoute r => Playlist(signedIn, r),
        MusicRoute r => new MusicViewModel(signedIn, r, MusicPlayer.For(signedIn)),
        ArtistRoute r => new ArtistViewModel(signedIn, r, MusicPlayer.For(signedIn)),
        AlbumRoute r => new AlbumViewModel(signedIn, r, MusicPlayer.For(signedIn)),
        NowPlayingRoute r => new NowPlayingViewModel(signedIn, r, MusicPlayer.For(signedIn)),
        YouTubeRoute r => new YouTubeViewModel(signedIn, r),
        ChannelRoute r => new ChannelViewModel(signedIn, r),
        VideoRoute r => new VideoViewModel(signedIn, r.VideoId),
        PlayerRoute r => new PlayerViewModel(signedIn, r),
        StationPlayerRoute r => new StationPlayerViewModel(signedIn, r),
        FriendsRoute => new FriendsViewModel(signedIn),
        RequestsRoute => new RequestsBrowseViewModel(signedIn),
        MyRequestsRoute => new MyRequestsViewModel(signedIn),
        RequestTitleRoute r => new RequestTitleViewModel(signedIn, r),
        _ => throw new NotSupportedException($"No screen for {route}."),
    };

    // A song found plays alone in the session's music player.
    private static SearchViewModel Search(SignedIn signedIn, SearchRoute route)
    {
        var search = new SearchViewModel(signedIn, route);
        search.SongPlayRequested += song => _ = MusicPlayer.For(signedIn).PlayAsync([song], 0, "Search");
        return search;
    }

    // A music playlist plays in the session's music player, as an album does.
    private static PlaylistViewModel Playlist(SignedIn signedIn, PlaylistRoute route)
    {
        var playlist = new PlaylistViewModel(signedIn, route);
        playlist.MusicPlayRequested += p => _ = MusicPlayer.For(signedIn).PlayAsync(p.Songs, p.Start, p.Name, p.PlaylistId, p.Shuffled);
        return playlist;
    }
}
