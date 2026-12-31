using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Stations;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class StationsPage : ScreenPage
{
    public StationsPage()
    {
        InitializeComponent();
    }

    public StationsViewModel ViewModel => (StationsViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void OpenTile(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StationTile tile) ViewModel.OpenCommand.Execute(tile);
    }

    private void TuneIn(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is StationTile tile) ViewModel.TuneInCommand.Execute(tile);
    }

    private void OpenFromMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is StationTile tile) ViewModel.OpenCommand.Execute(tile);
    }
}
