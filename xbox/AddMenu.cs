using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;
using RabbitEars.Xbox;
using Windows.UI.Xaml;

namespace RabbitEars.Ui;

/// <summary>The Xbox's half of <see cref="AddMenu"/>: its dialogs, which show over the one window.</summary>
public static partial class AddMenu
{
    private static partial SignedIn? Browsing() => App.Session.SignedIn;

    private static partial void Show(FrameworkElement at, AddToPlaylistViewModel add) => _ = new AddToPlaylistDialog(add).ShowAsync();

    private static partial void Show(FrameworkElement at, AddToStationViewModel add) => _ = new AddToStationDialog(add).ShowAsync();
}
