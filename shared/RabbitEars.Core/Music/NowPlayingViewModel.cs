using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Music;

/// <summary>Now playing: the song, its controls and Up next, all the player's; this screen loads nothing of its own.</summary>
public sealed partial class NowPlayingViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private bool detailsWanted;

    public NowPlayingViewModel(SignedIn signedIn, NowPlayingRoute route, MusicPlayer player)
    {
        _ = route;
        this.signedIn = signedIn;
        Player = player;
        Player.PropertyChanged += PlayerChanged;
    }

    public MusicPlayer Player { get; }

    /// <summary>The stream has file details: the info button shows.</summary>
    public bool OffersDetails => Player.Details.Count > 0;

    /// <summary>The art has turned over to the file details: the choice holds across songs, shown while one has them.</summary>
    public bool ShowsDetails => detailsWanted && OffersDetails;

    [RelayCommand]
    private void ToggleDetails()
    {
        if (!OffersDetails) return;
        detailsWanted = !detailsWanted;
        OnPropertyChanged(nameof(ShowsDetails));
    }

    private void PlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MusicPlayer.Details)) return;
        OnPropertyChanged(nameof(OffersDetails));
        OnPropertyChanged(nameof(ShowsDetails));
    }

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

    public override void Dispose()
    {
        Player.PropertyChanged -= PlayerChanged;
        base.Dispose();
    }
}
