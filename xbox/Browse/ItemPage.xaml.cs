using RabbitEars.Api.Models;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace RabbitEars.Xbox;

/// <summary>A movie, show, season or episode: header and actions, then what the view model has for its kind.</summary>
public sealed partial class ItemPage : ScreenPage
{
    private EpisodeRow? menuEpisode;

    public ItemPage()
    {
        InitializeComponent();
    }

    public ItemViewModel ViewModel => (ItemViewModel)Screen!;

    /// <summary>A kid has no playlists to add to.</summary>
    public bool CanAddToPlaylist => App.Session.SignedIn?.Profile.Kind == AccountKind.Adult;

    private async void OnAddToPlaylist(object sender, RoutedEventArgs e)
    {
        if (App.Session.SignedIn is not { } signedIn) return;
        var kind = ViewModel.Kind == DetailKind.Movie ? PlaylistKind.Movies : PlaylistKind.Tv;
        var add = new AddToPlaylistViewModel(signedIn, kind, ViewModel.ItemId, editionId: ViewModel.SelectedEdition?.Id);
        await new AddToPlaylistDialog(add).ShowAsync();
    }

    private async void OnAddToStation(object sender, RoutedEventArgs e)
    {
        if (App.Session.SignedIn is not { } signedIn) return;
        var kind = ViewModel.Kind == DetailKind.Movie ? PlaylistKind.Movies : PlaylistKind.Tv;
        var add = new AddToStationViewModel(signedIn, kind, ViewModel.ItemId, editionId: ViewModel.SelectedEdition?.Id);
        await new AddToStationDialog(add).ShowAsync();
    }

    private void OnSeeAll(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is HomeShelf { SeeAll: { } route }) Navigator?.Go(route);
    }

    private void OnNeighbor(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is Card card) Navigator?.Go(card.Route);
    }

    private void OnFor(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is ForChoice choice) ViewModel.SetForCommand.Execute(choice);
    }

    private void OnEpisode(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EpisodeRow row) Navigator?.Go(row.Route);
    }

    private void OnEpisodeMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        var list = (ListViewBase)sender;
        if (ItemUnder.Of(list, e.OriginalSource) is not EpisodeRow row || list.ContainerFromItem(row) is not FrameworkElement container) return;
        menuEpisode = row;
        ((MenuFlyout)Resources["EpisodeMenu"]).ShowAt(container);
        e.Handled = true;
    }

    private void OnMenuPlayEpisode(object sender, RoutedEventArgs e) => ViewModel.PlayEpisodeCommand.Execute(menuEpisode);
}
