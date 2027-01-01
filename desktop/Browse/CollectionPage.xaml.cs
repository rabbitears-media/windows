using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Api.Models;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Together;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class CollectionPage : ScreenPage
{
    public CollectionPage()
    {
        InitializeComponent();
    }

    public CollectionViewModel ViewModel => (CollectionViewModel)Screen!;

    /// <summary>Watch Together on the movie Play plays: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
    public TitleTogether Together { get; private set; } = null!;

    protected override void Appear(ScreenViewModel screen)
    {
        Together = TitleTogether.For(App.Session.SignedIn!, ViewModel, () => ViewModel.PlayItemId);
        _ = Together.AppearAsync();
        base.Appear(screen);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Together.Disappear();
        Together.Dispose();
    }

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void PlayRow(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CollectionRow row) ViewModel.PlayRowCommand.Execute(row);
    }

    // A click plays, so the menu leads with Go to details.
    private void RowMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is CollectionRow row) AddMenu.Open(this, (FrameworkElement)sender, row.Card, e, row.Card.Route);
    }

    private void MoreOpening(object sender, object e) => DownloadMenu.Set(DownloadEntry, KeepTarget.Collection(ViewModel.CollectionId, ViewModel.Name));

    private void Download(object sender, RoutedEventArgs e) => DownloadMenu.Choose(this, KeepTarget.Collection(ViewModel.CollectionId, ViewModel.Name));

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
