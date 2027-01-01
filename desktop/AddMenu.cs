using Microsoft.UI.Xaml;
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
}
