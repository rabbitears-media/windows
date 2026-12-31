using Microsoft.UI.Xaml;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class CollectionPage : ScreenPage
{
    public CollectionPage()
    {
        InitializeComponent();
    }

    public CollectionViewModel ViewModel => (CollectionViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private async void AddToPlaylist(object sender, RoutedEventArgs e)
    {
        var dialog = new AddToPlaylistDialog(new AddToPlaylistViewModel(App.Session.SignedIn!, PlaylistKind.Movies, collectionId: ViewModel.CollectionId))
        {
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
    }

    private async void AddToStation(object sender, RoutedEventArgs e)
    {
        var dialog = new AddToStationDialog(new AddToStationViewModel(App.Session.SignedIn!, PlaylistKind.Movies, collectionId: ViewModel.CollectionId))
        {
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
    }
}
