using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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

    private void OpenTileMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is PlaylistTile tile) ViewModel.OpenCommand.Execute(tile);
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
