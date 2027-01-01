using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Together;
using RabbitEars.Ui;
using Point = Windows.Foundation.Point;

namespace RabbitEars.Desktop;

/// <summary>A playlist's menu, as macOS draws it: its right-click menu wherever the playlist shows (a tile, or the sidebar), and its page's More.</summary>
public static class PlaylistMenu
{
    /// <summary>
    /// Shows the menu of the playlist <paramref name="read"/> reads, at <paramref name="at"/> (at <paramref name="point"/> of it, when
    /// the menu came from a pointer). <paramref name="reload"/> runs after a change the menu made, for a list that holds the playlist.
    /// The playlist's view model is disposed once the menu closes; a failed read shows as a toast.
    /// </summary>
    public static async Task ShowAsync(FrameworkElement owner, Task<PlaylistViewModel> read, FrameworkElement at, Point? point, Func<Task> reload)
    {
        var menu = await read;
        if (menu.Error is { } error)
        {
            menu.Dispose();
            Toasts.Show(error);
            return;
        }
        var flyout = Of(owner, menu, reload, tile: true, together: null);
        flyout.Closed += (_, _) => menu.Dispose();
        if (point is { } pointed) flyout.ShowAt(at, pointed);
        else flyout.ShowAt(at);
    }

    /// <summary>The page's More under <paramref name="button"/>: the tile's menu less Play, Watched and Favorite, which the page shows as buttons, and with Watch Together. The page follows its own changes.</summary>
    public static void ShowMore(FrameworkElement owner, FrameworkElement button, PlaylistViewModel page, TitleTogether together)
    {
        var flyout = Of(owner, page, () => Task.CompletedTask, tile: false, together);
        if (flyout.Items.Count == 0) return;
        flyout.Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft;
        flyout.ShowAt(button);
    }

    private static MenuFlyout Of(FrameworkElement owner, PlaylistViewModel menu, Func<Task> reload, bool tile, TitleTogether? together)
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
        // The menu's own writes hold their live echoes, so the list reads itself again once one is done.
        async void Changed(Task done)
        {
            await done;
            if (menu.ActionError is { } failed) Toasts.Show(failed);
            await reload();
        }
        var root = owner.XamlRoot;

        if (tile)
        {
            if (menu.CanPlay) Item(menu.PlayLabel, () => menu.PlayCommand.Execute(null), menu.PlaysNow);
            if (menu.CanMarkWatched) Item(menu.WatchedLabel, () => Changed(menu.ToggleWatchedCommand.ExecuteAsync(null)));
            Item(menu.FavoriteLabel, () => Changed(menu.ToggleFavoriteCommand.ExecuteAsync(null)));
            Section();
        }
        if (menu.HasProgress)
        {
            Item("Start over", () => menu.StartOverCommand.Execute(null));
            Item("Skip to next", () => Changed(menu.SkipToNextCommand.ExecuteAsync(null)));
            Item("Clear progress", () => Changed(menu.ClearProgressCommand.ExecuteAsync(null)));
            Section();
        }
        if (together?.CanOpen == true) Item("Watch Together", () => together.OpenCommand.Execute(null));
        if (DownloadMenu.Item(owner, KeepTarget.Of(menu.Adds)) is { } download) flyout.Items.Add(download);
        Section();
        if (AddMenu.IsAdult && menu.Adds is { } adds)
        {
            Item("Add to playlist", () => AddMenu.AddToPlaylist(owner, adds));
            Item("Add to station", () => AddMenu.AddToStation(owner, adds));
            Section();
        }
        if (menu.CanManage)
        {
            Item("Share", () => Changed(PlaylistDialogs.ShowSharesAsync(root, menu)));
            if (menu.CanEditRules) Item("Edit rules…", () => Changed(PlaylistDialogs.EditRulesAsync(root, menu)), menu.Online);
            Item("Rename", () => Changed(PlaylistDialogs.RenameAsync(root, menu)));
            Item("Set image…", () => Changed(PlaylistDialogs.SetImageAsync(root, menu)));
            if (menu.HasImage) Item("Remove image", () => Changed(menu.RemoveImageCommand.ExecuteAsync(null)));
            Item("Delete", () => Changed(PlaylistDialogs.DeleteAsync(root, menu)));
        }
        if (flyout.Items.Count > 0 && flyout.Items[flyout.Items.Count - 1] is MenuFlyoutSeparator) flyout.Items.RemoveAt(flyout.Items.Count - 1);
        return flyout;
    }
}
