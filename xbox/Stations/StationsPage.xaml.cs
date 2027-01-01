using RabbitEars.Core.Stations;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace RabbitEars.Xbox;

/// <summary>The stations the profile may see, a row per kind: A tunes a station in, the Menu button opens its page.</summary>
public sealed partial class StationsPage : ScreenPage
{
    private StationTile? menuTile;

    public StationsPage()
    {
        InitializeComponent();
    }

    public StationsViewModel ViewModel => (StationsViewModel)Screen!;

    private void OnTile(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StationTile tile) ViewModel.TuneInCommand.Execute(tile);
    }

    private void OnTileMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        var list = (ListViewBase)sender;
        if (ItemUnder.Of(list, e.OriginalSource) is not StationTile tile || list.ContainerFromItem(tile) is not FrameworkElement container) return;
        menuTile = tile;
        ((MenuFlyout)Resources["TileMenu"]).ShowAt(container);
        e.Handled = true;
    }

    private void OnMenuOpen(object sender, RoutedEventArgs e) => ViewModel.OpenCommand.Execute(menuTile);
}
