using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core;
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

    static partial void Downloads(FrameworkElement page, MenuFlyout menu, AddTarget? adds)
    {
        if (DownloadMenu.Item(page, KeepTarget.Of(adds)) is { } item) menu.Items.Add(item);
    }
}
