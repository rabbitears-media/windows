using RabbitEars.Core.Playlists;
using RabbitEars.Ui;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>The profile's playlists and those shared with it, a row per kind.</summary>
public sealed partial class PlaylistsPage : ScreenPage
{
    public PlaylistsPage()
    {
        InitializeComponent();
    }

    public PlaylistsViewModel ViewModel => (PlaylistsViewModel)Screen!;

    private void OnTile(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PlaylistTile tile) ViewModel.OpenCommand.Execute(tile);
    }
}
