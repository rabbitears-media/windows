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

/// <summary>
/// The Collections, Playlists or Stations a Movies, TV, Music or YouTube page shows in place of its
/// titles: A opens a collection or playlist and tunes a station in; the Menu button on a station opens
/// its page. The page sets <see cref="ViewModel"/> before it loads, and owns the view model.
/// </summary>
public sealed partial class KindLists : UserControl
{
    private KindViews viewModel = null!;
    private StationTile? menuTile;

    public KindLists()
    {
        InitializeComponent();
    }

    public KindViews ViewModel
    {
        get => viewModel;
        set
        {
            viewModel = value;
            // Poster playlists for movies and TV, square for music, landscape for YouTube; stations are landscape except for music.
            PlaylistGrid.ItemContainerStyle = CardStyle(value.Kind is PlaylistKind.Movies or PlaylistKind.Tv ? "PosterCard" : value.Kind == PlaylistKind.Music ? "SquareCard" : "LandscapeCard");
            StationGrid.ItemContainerStyle = CardStyle(value.Kind == PlaylistKind.Music ? "SquareCard" : "LandscapeCard");
        }
    }

    private static Style CardStyle(string key) => (Style)Application.Current.Resources[key];

    private void OnCollection(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Card card) ViewModel.Open(card);
    }

    private void OnPlaylist(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PlaylistTile tile) ViewModel.Playlists.OpenCommand.Execute(tile);
    }

    private void OnStation(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StationTile tile) ViewModel.Stations.TuneInCommand.Execute(tile);
    }

    private void OnStationMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        var list = (ListViewBase)sender;
        if (ItemUnder.Of(list, e.OriginalSource) is not StationTile tile || list.ContainerFromItem(tile) is not FrameworkElement container) return;
        menuTile = tile;
        ((MenuFlyout)Resources["StationMenu"]).ShowAt(container);
        e.Handled = true;
    }

    private void OnStationOpen(object sender, RoutedEventArgs e) => ViewModel.Stations.OpenCommand.Execute(menuTile);

    private void OnRetry(object sender, RoutedEventArgs e)
    {
        ScreenViewModel? screen = ((FrameworkElement)sender).Tag switch
        {
            "Collections" => ViewModel.Collections,
            "Playlists" => ViewModel.Playlists,
            _ => ViewModel.Stations,
        };
        if (screen is not null) _ = screen.ReloadAsync();
    }
}
