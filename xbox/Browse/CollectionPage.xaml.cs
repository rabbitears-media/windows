using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using RabbitEars.Ui;
using Windows.UI.Xaml;

namespace RabbitEars.Xbox;

/// <summary>A movie collection: its place and actions, then its movies.</summary>
public sealed partial class CollectionPage : ScreenPage
{
    public CollectionPage()
    {
        InitializeComponent();
    }

    public CollectionViewModel ViewModel => (CollectionViewModel)Screen!;

    /// <summary>A kid has no playlists to add to.</summary>
    public bool CanAddToPlaylist => App.Session.SignedIn?.Profile.Kind == AccountKind.Adult;

    private async void OnAddToPlaylist(object sender, RoutedEventArgs e)
    {
        if (App.Session.SignedIn is not { } signedIn) return;
        var add = new AddToPlaylistViewModel(signedIn, PlaylistKind.Movies, collectionId: ViewModel.CollectionId);
        await new AddToPlaylistDialog(add).ShowAsync();
    }

    private async void OnAddToStation(object sender, RoutedEventArgs e)
    {
        if (App.Session.SignedIn is not { } signedIn) return;
        var add = new AddToStationViewModel(signedIn, PlaylistKind.Movies, collectionId: ViewModel.CollectionId);
        await new AddToStationDialog(add).ShowAsync();
    }
}
