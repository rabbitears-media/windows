using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class PlaylistsPage : ScreenPage
{
    public PlaylistsPage()
    {
        InitializeComponent();
    }

    public PlaylistsViewModel ViewModel => (PlaylistsViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void OpenTile(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PlaylistTile tile) ViewModel.OpenCommand.Execute(tile);
    }

    // A tile's right-click menu is the playlist's More, as macOS draws it for a tile, from the playlist read when asked.
    private async void TileMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        var list = (ListViewBase)sender;
        if (ItemUnder.Of(list, e.OriginalSource) is not PlaylistTile tile || list.ContainerFromItem(tile) is not FrameworkElement at) return;
        e.Handled = true;
        var pointed = e.TryGetPosition(at, out var point);
        await PlaylistMenu.ShowAsync(this, ViewModel.ReadMenuAsync(tile), at, pointed ? point : null, ViewModel.ReloadAsync);
    }

    // A smart playlist is made by its rules: the rules editor makes it, and opens it, once they are saved.
    private async void NewPlaylist(object sender, RoutedEventArgs e)
    {
        var dialog = new NameDialog("New playlist", "Create", "", true, CreateAsync) { XamlRoot = XamlRoot };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || !dialog.Smart) return;
        if (ViewModel.CreateSmartRules(dialog.Kind, dialog.PlaylistName) is { } rules)
            await new SmartRulesDialog(rules) { XamlRoot = XamlRoot }.ShowAsync();
    }

    private async Task<string?> CreateAsync(PlaylistKind kind, string name) =>
        (await ViewModel.CreateAsync(kind, name)) ? null : ViewModel.CreateError ?? "Enter a name.";
}
