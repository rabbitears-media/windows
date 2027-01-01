using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>
/// The Collections, Playlists or Stations a Movies, TV, Music or YouTube page shows in place of its
/// titles. The page sets <see cref="ViewModel"/> before it loads, and owns the view model.
/// </summary>
public sealed partial class KindListsView : UserControl
{
    private KindViews viewModel = null!;

    public KindListsView()
    {
        InitializeComponent();
    }

    public KindViews ViewModel
    {
        get => viewModel;
        set
        {
            viewModel = value;
            // Music stations are square tiles, as in the Stations page; the rest are landscape.
            StationGrid.ItemContainerStyle = (Style)Resources[value.Kind == PlaylistKind.Music ? "SquareStation" : "LandscapeStation"];
        }
    }

    private void OpenCollection(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Card card) ViewModel.Open(card);
    }

    private void OpenPlaylist(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PlaylistTile tile) ViewModel.Playlists.OpenCommand.Execute(tile);
    }

    private void OpenStation(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StationTile tile) ViewModel.Stations.OpenCommand.Execute(tile);
    }

    private void TuneIn(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is StationTile tile) ViewModel.Stations.TuneInCommand.Execute(tile);
    }

    private void OpenFromMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is StationTile tile) ViewModel.Stations.OpenCommand.Execute(tile);
    }

    // A tile's right-click menu is the playlist's More, as the Playlists page draws it.
    private async void OnPlaylistMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        var list = (ListViewBase)sender;
        if (ItemUnder.Of(list, e.OriginalSource) is not PlaylistTile tile || list.ContainerFromItem(tile) is not FrameworkElement at) return;
        e.Handled = true;
        var pointed = e.TryGetPosition(at, out var point);
        await PlaylistMenu.ShowAsync(this, ViewModel.Playlists.ReadMenuAsync(tile), at, pointed ? point : null, ViewModel.Playlists.ReloadAsync);
    }

    // A smart playlist is made by its rules: the rules editor makes it, and opens it, once they are saved.
    private async void NewPlaylist(object sender, RoutedEventArgs e)
    {
        var dialog = new NameDialog("New playlist", "Create", "", true, CreateAsync, ViewModel.Kind) { XamlRoot = XamlRoot };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || !dialog.Smart) return;
        if (ViewModel.Playlists.CreateSmartRules(dialog.Kind, dialog.PlaylistName) is { } rules)
            await new SmartRulesDialog(rules) { XamlRoot = XamlRoot }.ShowAsync();
    }

    private async Task<string?> CreateAsync(PlaylistKind kind, string name) =>
        (await ViewModel.Playlists.CreateAsync(kind, name)) ? null : ViewModel.Playlists.CreateError ?? "Enter a name.";
}
