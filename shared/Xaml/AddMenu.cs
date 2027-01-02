#if UWP
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation.Peers;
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
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;

namespace RabbitEars.Ui;

/// <summary>
/// The More menu of a tile or row, opened by right-click (desktop) or the Menu button (Xbox), and of a
/// page's More button: <see cref="ItemMenu"/>'s rows between separators. A row with no such menu, as a
/// playlist's, offers an adult Add to playlist and Add to station (<see cref="AddTarget.Of"/>). Each
/// app shows its own Add dialogs.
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

    /// <summary>A page's ContextRequested that nothing under it took: the menu of the tile or row it came from.</summary>
    public static void Open(ScreenPage page, ContextRequestedEventArgs e)
    {
        if (!e.Handled && Under(page, e.OriginalSource, r => ItemMenu.Has(r, page.Screen) || (IsAdult && AddTarget.Of(r) is not null)) is { } found)
            Open(page, found.Element, found.Row, e);
    }

    /// <summary>
    /// The menu of row at element, for a ContextRequested a page takes itself: on something no list
    /// holds, as Home's hero, or on a tile a click plays, whose menu leads with Go to details.
    /// </summary>
    public static void Open(ScreenPage page, FrameworkElement element, object row, ContextRequestedEventArgs e, Route? details = null)
    {
        e.Handled = true;
#if UWP
        _ = OpenAsync(page, element, row, null, details);
#else
        _ = OpenAsync(page, element, row, e.TryGetPosition(element, out var point) ? point : (global::Windows.Foundation.Point?)null, details);
#endif
    }

    /// <summary>
    /// A page's More, under its button: the menu of the page's route, less Play, Watched and Favorite,
    /// which the page shows as buttons. take runs a row the page runs itself, as Watch Together or a
    /// Start over in the edition chosen there, and answers whether it did; a For choice comes to it as
    /// For's row with the choice as its Checked.
    /// </summary>
    public static async Task ShowMoreAsync(ScreenPage page, FrameworkElement button, Route route, bool watchTogether = false,
        bool? inProgress = null, Func<MenuEntry, bool>? take = null)
    {
        if (Browsing() is not { } signedIn) return;
        if (await ItemMenu.ReadAsync(signedIn, route, page.Screen, tile: false, watchTogether, inProgress) is { Sections.Count: > 0 } menu)
            Show(Build(menu.Sections, Runner(page, menu, take), menu.NeedsServer), button, null);
    }

    /// <summary>The More of a page <see cref="ItemMenu"/> has no menu for, as a playlist's: run runs each row, For's with its choice as Checked.</summary>
    public static void ShowMore(FrameworkElement button, IReadOnlyList<IReadOnlyList<MenuEntry>> sections, Action<MenuEntry> run) =>
        Show(Build(sections, run), button, null);

    private static async Task OpenAsync(ScreenPage page, FrameworkElement element, object row, global::Windows.Foundation.Point? at, Route? details)
    {
        var menu = Browsing() is { } signedIn ? await ItemMenu.ReadAsync(signedIn, row, page.Screen) : null;
        var flyout = menu is not null ? Build(menu.Sections, Runner(page, menu, null), menu.NeedsServer) : Adds(page, row);
        Lead(page, row, flyout);
        if (details is not null && page.Navigator is { } navigator)
        {
            if (flyout.Items.Count > 0) flyout.Items.Insert(0, new MenuFlyoutSeparator());
            flyout.Items.Insert(0, Item("Go to details", () => navigator.Go(details)));
        }
        Show(flyout, element, at);
    }

    /// <summary>The sections between separators; a row needsServer says is off shows dimmed, saying so.</summary>
    private static MenuFlyout Build(IReadOnlyList<IReadOnlyList<MenuEntry>> sections, Action<MenuEntry> choose, Func<MenuEntry, bool>? needsServer = null)
    {
        var flyout = new MenuFlyout();
        var opened = 0L;
        flyout.Opened += (_, _) => opened = Environment.TickCount64;
        foreach (var section in sections)
        {
            if (flyout.Items.Count > 0) flyout.Items.Add(new MenuFlyoutSeparator());
            foreach (var entry in section)
            {
                if (entry.Action == MenuAction.For)
                {
                    flyout.Items.Add(For(entry, choose));
                    continue;
                }
                // Dismiss has no undo: the release of the press that opened the menu must not press it.
                var item = Item(entry.Title, () =>
                {
                    if (entry.Action is MenuAction.Dismiss or MenuAction.DismissRun && Environment.TickCount64 - opened < ReleaseGuardMs) return;
                    choose(entry);
                });
                if (needsServer?.Invoke(entry) == true)
                {
                    item.IsEnabled = false;
                    ToolTipService.SetToolTip(item, SignedIn.NeedsServer);
                }
                flyout.Items.Add(item);
            }
        }
        return flyout;
    }

#if UWP
    private const long ReleaseGuardMs = 600;
#else
    // A mouse opens and clicks faster than that.
    private const long ReleaseGuardMs = 0;
#endif

    /// <summary>For's choices, the mark checked.</summary>
    private static MenuFlyoutSubItem For(MenuEntry entry, Action<MenuEntry> choose)
    {
        var sub = Sized(new MenuFlyoutSubItem { Text = entry.Title });
        foreach (var choice in entry.Choices)
        {
            var item = Sized(new ToggleMenuFlyoutItem { Text = choice.Name, IsChecked = choice == entry.Checked });
            item.Click += (sender, args) => choose(entry with { Checked = choice });
            sub.Items.Add(item);
        }
        return sub;
    }

    private static Action<MenuEntry> Runner(FrameworkElement page, ItemMenu menu, Func<MenuEntry, bool>? take) => entry =>
    {
        if (take?.Invoke(entry) == true) return;
        if (entry.Action == MenuAction.AddToPlaylist) AddToPlaylist(page, menu.Adds);
        else if (entry.Action == MenuAction.AddToStation) AddToStation(page, menu.Adds);
        else if (entry.Action == MenuAction.Download) Download(page, menu.Keeps);
        else _ = TellAsync(entry is { Action: MenuAction.For, Checked: { } choice } ? menu.ChooseAsync(choice) : menu.RunAsync(entry));
    };

    private static async Task TellAsync(Task<string?> run)
    {
        if (await run is { } notice) Toasts.Show(notice);
    }

    /// <summary>The nearest tile or row the event source is in or is, up to the page, that wanted takes.</summary>
    private static (FrameworkElement Element, object Row)? Under(ScreenPage page, object? source, Func<object?, bool> wanted)
    {
        for (var node = source as DependencyObject; node is not null && !ReferenceEquals(node, page); node = VisualTreeHelper.GetParent(node))
        {
            if (node is not FrameworkElement element) continue;
            if (new[] { (element as ContentControl)?.Content, element.DataContext }.FirstOrDefault(wanted) is { } row) return (element, row);
        }
        return null;
    }

#if UWP
    private const VirtualKey MediaNext = (VirtualKey)176, MediaPrevious = (VirtualKey)177, MediaPlayPause = (VirtualKey)179, MediaPlay = (VirtualKey)250;

    /// <summary>
    /// A remote's play, next or previous key, which it takes: play on a Play button presses it, and on a
    /// tile or row runs its menu's Play, a station's tuning in; every other goes to the music player.
    /// </summary>
    public static bool PlayKey(ScreenPage page, VirtualKey key)
    {
        if (key is not (MediaNext or MediaPrevious or MediaPlayPause or MediaPlay) || Browsing() is not { } signedIn) return false;
        _ = PlayKeyAsync(page, signedIn, key);
        return true;
    }

    private static async Task PlayKeyAsync(ScreenPage page, SignedIn signedIn, VirtualKey key)
    {
        if (key is MediaPlayPause or MediaPlay)
        {
            var focused = FocusManager.GetFocusedElement();
            if (focused is Button { Name: "PlayButton" or "LobbyPlay" } button)
            {
                new ButtonAutomationPeer(button).Invoke();
                return;
            }
            var row = Under(page, focused, r => r is StationTile or Card { Route: StationPlayerRoute } || ItemMenu.Has(r, page.Screen))?.Row;
            if (row is StationTile tile)
            {
                signedIn.Navigator.Go(new StationPlayerRoute(tile.Id));
                return;
            }
            if (row is Card { Route: StationPlayerRoute tune })
            {
                signedIn.Navigator.Go(tune);
                return;
            }
            if (row is not null && await ItemMenu.ReadAsync(signedIn, row, page.Screen) is { } menu && MoreMenu.Play(menu.Sections) is { } play)
            {
                await TellAsync(menu.RunAsync(play));
                return;
            }
        }
        var music = MusicPlayer.For(signedIn);
        await (key switch
        {
            MediaNext => music.NextAsync(),
            MediaPrevious => music.PreviousAsync(),
            _ => music.ToggleAsync(),
        });
    }
#endif

    private static MenuFlyout Adds(FrameworkElement page, object row)
    {
        var flyout = new MenuFlyout();
        if (IsAdult && AddTarget.Of(row) is { } target)
        {
            flyout.Items.Add(Item("Add to playlist", () => AddToPlaylist(page, target)));
            flyout.Items.Add(Item("Add to station", () => AddToStation(page, target)));
        }
        return flyout;
    }

    private static void Show(MenuFlyout flyout, FrameworkElement at, global::Windows.Foundation.Point? point)
    {
        if (flyout.Items.Count == 0) return;
#if UWP
        flyout.ShowAt(at);
#else
        if (point is { } p) flyout.ShowAt(at, p);
        else flyout.ShowAt(at);
#endif
    }

    private static MenuFlyoutItem Item(string text, Action choose)
    {
        var item = Sized(new MenuFlyoutItem { Text = text });
        item.Click += (_, _) => choose();
        return item;
    }

    /// <summary>The Xbox's menus read from across the room.</summary>
    private static T Sized<T>(T item)
        where T : Control
    {
#if UWP
        item.FontSize = 28;
#endif
        return item;
    }

    private static partial SignedIn? Browsing();

    private static partial void Show(FrameworkElement at, AddToPlaylistViewModel add);

    private static partial void Show(FrameworkElement at, AddToStationViewModel add);

    /// <summary>Rows the app puts at the head of a tile's menu, before its Go to details; the desktop adds Select.</summary>
    static partial void Lead(ScreenPage page, object row, MenuFlyout flyout);

    /// <summary>Download or Remove download, where the app downloads; Xbox does not.</summary>
    static partial void Download(FrameworkElement at, KeepTarget target);
}
