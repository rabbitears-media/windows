using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Api.Models;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class ItemPage : ScreenPage
{
    public ItemPage()
    {
        InitializeComponent();
    }

    public ItemViewModel ViewModel => (ItemViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void SeeAll(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Route route) Navigator?.Go(route);
    }

    private void OpenEpisode(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EpisodeRow row) Navigator?.Go(row.Route);
    }

    private void PlayEpisode(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EpisodeRow row) ViewModel.PlayEpisodeCommand.Execute(row);
    }

    private void OpenNextUp(object sender, RoutedEventArgs e)
    {
        if (ViewModel.NextUp is { } row) Navigator?.Go(row.Route);
    }

    private void OpenNeighbor(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Card card) Navigator?.Go(card.Route);
    }

    private void ChooseFor(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is ForChoice choice && choice.Audience != ViewModel.ForSetting) ViewModel.SetForCommand.Execute(choice);
    }

    private async void AddToPlaylist(object sender, RoutedEventArgs e)
    {
        var kind = ViewModel.Kind == DetailKind.Movie ? PlaylistKind.Movies : PlaylistKind.Tv;
        var edition = ViewModel.HasEditions ? ViewModel.SelectedEdition?.Id : null;
        var dialog = new AddToPlaylistDialog(new AddToPlaylistViewModel(App.Session.SignedIn!, kind, ViewModel.ItemId, null, edition))
        {
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
    }

    private async void AddToStation(object sender, RoutedEventArgs e)
    {
        var kind = ViewModel.Kind == DetailKind.Movie ? PlaylistKind.Movies : PlaylistKind.Tv;
        var edition = ViewModel.HasEditions ? ViewModel.SelectedEdition?.Id : null;
        var dialog = new AddToStationDialog(new AddToStationViewModel(App.Session.SignedIn!, kind, ViewModel.ItemId, null, edition))
        {
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
    }
}
