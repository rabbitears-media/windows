#if UWP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
#endif
using RabbitEars.Core;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;

namespace RabbitEars.Ui;

/// <summary>
/// Add to playlist and Add to station, for an adult: the right-click (desktop) or Menu-button (Xbox)
/// menu of any tile or row that adds something (<see cref="AddTarget.Of"/>), and the dialogs a page's
/// own menu opens. Each app shows its own dialogs.
/// </summary>
public static partial class AddMenu
{
    public static bool IsAdult => Browsing()?.Profile.Kind == RabbitEars.Api.Models.AccountKind.Adult;

    /// <summary>A page's own Add to playlist and Add to station: shown for an adult while the page has something to add.</summary>
    public static Visibility Offers(AddTarget? target) => global::RabbitEars.Ui.Show.If(IsAdult && target is not null);

    public static void AddToPlaylist(FrameworkElement at, AddTarget target)
    {
        if (Browsing() is { } signedIn) Show(at, new AddToPlaylistViewModel(signedIn, target));
    }

    public static void AddToStation(FrameworkElement at, AddTarget target)
    {
        if (Browsing() is { } signedIn) Show(at, new AddToStationViewModel(signedIn, target));
    }

    /// <summary>
    /// A page's ContextRequested that nothing under it took: the menu of the tile or row it came from,
    /// when that adds something, or is a song the screen plays on choosing it, whose menu opens its album.
    /// </summary>
    public static void Open(FrameworkElement page, ContextRequestedEventArgs e)
    {
        if (e.Handled) return;
        for (var node = e.OriginalSource as DependencyObject; node is not null && !ReferenceEquals(node, page); node = VisualTreeHelper.GetParent(node))
        {
            if (node is not FrameworkElement element) continue;
            var content = (element as ContentControl)?.Content ?? element.DataContext;
            var adds = AddTarget.Of((element as ContentControl)?.Content) ?? AddTarget.Of(element.DataContext);
            var target = IsAdult ? adds : null;
            var album = page is ScreenPage { Screen: { } screen, Navigator: { } navigator } && content is Card { Route: AlbumRoute route } card && screen.Plays(card)
                ? () => navigator.Go(route)
                : (Action?)null;
            if (adds is null && album is null) continue;
            var menu = new MenuFlyout();
            Downloads(page, menu, adds);
            if (album is not null) menu.Items.Add(Item("Go to album", album));
            if (target is not null)
            {
                menu.Items.Add(Item("Add to playlist", () => AddToPlaylist(page, target)));
                menu.Items.Add(Item("Add to station", () => AddToStation(page, target)));
            }
            if (menu.Items.Count == 0) continue;
#if UWP
            menu.ShowAt(element);
#else
            if (e.TryGetPosition(element, out var point)) menu.ShowAt(element, point);
            else menu.ShowAt(element);
#endif
            e.Handled = true;
            return;
        }
    }

    private static MenuFlyoutItem Item(string text, Action choose)
    {
#if UWP
        var item = new MenuFlyoutItem { Text = text, FontSize = 28 };
#else
        var item = new MenuFlyoutItem { Text = text };
#endif
        item.Click += (_, _) => choose();
        return item;
    }

    private static partial SignedIn? Browsing();

    private static partial void Show(FrameworkElement at, AddToPlaylistViewModel add);

    private static partial void Show(FrameworkElement at, AddToStationViewModel add);

    /// <summary>The Download entry, for any profile, where the app downloads; Xbox does not.</summary>
    static partial void Downloads(FrameworkElement page, MenuFlyout menu, AddTarget? adds);
}
