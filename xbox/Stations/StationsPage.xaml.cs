using RabbitEars.Core.Stations;
using RabbitEars.Ui;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>The stations the profile may see, a row per kind: A tunes a station in.</summary>
public sealed partial class StationsPage : ScreenPage
{
    public StationsPage()
    {
        InitializeComponent();
    }

    public StationsViewModel ViewModel => (StationsViewModel)Screen!;

    private void OnTile(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StationTile tile) ViewModel.TuneInCommand.Execute(tile);
    }
}
