using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;
using RabbitEars.Desktop;

namespace RabbitEars.Ui;

/// <summary>The desktop's half of <see cref="AddMenu"/>: its dialogs, over the window the menu was in.</summary>
public static partial class AddMenu
{
    private static partial SignedIn? Browsing() => App.Session.SignedIn;

    private static partial void Show(FrameworkElement at, AddToPlaylistViewModel add) =>
        _ = new AddToPlaylistDialog(add) { XamlRoot = at.XamlRoot }.ShowAsync();

    private static partial void Show(FrameworkElement at, AddToStationViewModel add) =>
        _ = new AddToStationDialog(add) { XamlRoot = at.XamlRoot }.ShowAsync();

    static partial void Download(FrameworkElement at, KeepTarget target) => DownloadMenu.Choose(at, target);

    // Select heads the menu of a tile the page's lists hold, and starts selecting with it picked.
    static partial void Lead(ScreenPage page, object row, MenuFlyout flyout)
    {
        if (page is not ISelectsTiles { Selection.Offers: true } picker || picker.Lists.FirstOrDefault(l => l.Items.Contains(row)) is not { } list) return;
        if (flyout.Items.Count > 0) flyout.Items.Insert(0, new MenuFlyoutSeparator());
        flyout.Items.Insert(0, Item("Select", () => SelectionSync.Start(list, picker.Selection, row)));
    }
}
