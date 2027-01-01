using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Downloads;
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
        var menu = await ViewModel.ReadMenuAsync(tile);
        if (menu.Error is { } error)
        {
            menu.Dispose();
            Toasts.Show(error);
            return;
        }
        var flyout = TileMenuOf(menu);
        flyout.Closed += (_, _) => menu.Dispose();
        if (pointed) flyout.ShowAt(at, point);
        else flyout.ShowAt(at);
    }

    private MenuFlyout TileMenuOf(PlaylistViewModel menu)
    {
        var flyout = new MenuFlyout();
        void Item(string text, Action choose, bool enabled = true)
        {
            var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled };
            item.Click += (_, _) => choose();
            flyout.Items.Add(item);
        }
        void Section()
        {
            if (flyout.Items.Count > 0 && flyout.Items[flyout.Items.Count - 1] is not MenuFlyoutSeparator) flyout.Items.Add(new MenuFlyoutSeparator());
        }

        if (menu.CanPlay) Item(menu.PlayLabel, () => menu.PlayCommand.Execute(null), menu.PlaysNow);
        if (menu.CanMarkWatched) Item(menu.WatchedLabel, () => Changed(menu, menu.ToggleWatchedCommand.ExecuteAsync(null)));
        Item(menu.FavoriteLabel, () => Changed(menu, menu.ToggleFavoriteCommand.ExecuteAsync(null)));
        Section();
        if (menu.HasProgress)
        {
            Item("Start over", () => menu.StartOverCommand.Execute(null));
            Item("Skip to next", () => Changed(menu, menu.SkipToNextCommand.ExecuteAsync(null)));
            Item("Clear progress", () => Changed(menu, menu.ClearProgressCommand.ExecuteAsync(null)));
            Section();
        }
        if (DownloadMenu.Item(this, KeepTarget.Of(menu.Adds)) is { } download)
        {
            flyout.Items.Add(download);
            Section();
        }
        if (AddMenu.IsAdult && menu.Adds is { } adds)
        {
            Item("Add to playlist", () => AddMenu.AddToPlaylist(this, adds));
            Item("Add to station", () => AddMenu.AddToStation(this, adds));
            Section();
        }
        if (menu.CanManage)
        {
            Item("Share", () => Changed(menu, PlaylistDialogs.ShowSharesAsync(XamlRoot, menu)));
            if (menu.CanEditRules) Item("Edit rules…", () => Changed(menu, PlaylistDialogs.EditRulesAsync(XamlRoot, menu)), menu.Online);
            Item("Rename", () => Changed(menu, PlaylistDialogs.RenameAsync(XamlRoot, menu)));
            Item("Set image…", () => Changed(menu, PlaylistDialogs.SetImageAsync(XamlRoot, menu)));
            if (menu.HasImage) Item("Remove image", () => Changed(menu, menu.RemoveImageCommand.ExecuteAsync(null)));
            Item("Delete", () => Changed(menu, PlaylistDialogs.DeleteAsync(XamlRoot, menu)));
        }
        if (flyout.Items.Count > 0 && flyout.Items[flyout.Items.Count - 1] is MenuFlyoutSeparator) flyout.Items.RemoveAt(flyout.Items.Count - 1);
        return flyout;
    }

    // The menu's own writes hold their live echoes, so this list reads itself again once one is done.
    private async void Changed(PlaylistViewModel menu, Task done)
    {
        await done;
        if (menu.ActionError is { } failed) Toasts.Show(failed);
        await ViewModel.ReloadAsync();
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
