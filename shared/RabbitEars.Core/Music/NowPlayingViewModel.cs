using CommunityToolkit.Mvvm.Input;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Music;

/// <summary>Now playing: the song, its controls and Up next, all the player's; this screen loads nothing of its own.</summary>
public sealed partial class NowPlayingViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;

    public NowPlayingViewModel(SignedIn signedIn, NowPlayingRoute route, MusicPlayer player)
    {
        _ = route;
        this.signedIn = signedIn;
        Player = player;
    }

    public MusicPlayer Player { get; }

    [RelayCommand]
    private void OpenArtist()
    {
        if (Player.ArtistId is { } artist) signedIn.Navigator.Go(new ArtistRoute(artist));
    }

    [RelayCommand]
    private void OpenAlbum()
    {
        if (Player.AlbumId is { } album) signedIn.Navigator.Go(new AlbumRoute(album));
    }

    protected override Task LoadAsync(CancellationToken cancel) => Task.CompletedTask;
}
