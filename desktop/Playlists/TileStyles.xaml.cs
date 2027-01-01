using Microsoft.UI.Xaml;
using RabbitEars.Core.Stations;

namespace RabbitEars.Desktop;

public sealed partial class TileStyles : ResourceDictionary
{
    public TileStyles() => InitializeComponent();

    // A station tile's Tune in and Open go through the signed-in navigator, whichever list shows the tile.
    private void TuneIn(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is StationTile tile) App.Session.SignedIn?.Navigator.Go(StationText.TuneIn(tile.Id, tile.IsMusic));
    }

    private void OpenFromMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is StationTile tile) App.Session.SignedIn?.Navigator.Go(tile.Card.Route);
    }
}
