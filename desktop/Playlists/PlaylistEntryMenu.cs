using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core;
using RabbitEars.Core.Playlists;

namespace RabbitEars.Ui;

public static partial class AddMenu
{
    /// <summary>
    /// A playlist entry's right-click menu: its tile's, playing from the entry, then Remove where the entries may
    /// be edited (<paramref name="remove"/>). An entry with no menu of its own, a collection's, offers Play alone.
    /// </summary>
    public static async Task OpenEntryAsync(ScreenPage page, FrameworkElement element, EntryRow row, global::Windows.Foundation.Point? at, Action play, Action? remove)
    {
        var menu = Browsing() is { } signedIn ? await ItemMenu.ReadAsync(signedIn, row, page.Screen) : null;
        var flyout = menu is not null ? Build(menu.Sections, Runner(page, menu, null), menu.NeedsServer) : Build([[new MenuEntry(MenuAction.Play)]], _ => play());
        if (remove is not null)
        {
            if (flyout.Items.Count > 0) flyout.Items.Add(new MenuFlyoutSeparator());
            flyout.Items.Add(Item("Remove", remove));
        }
        Show(flyout, element, at);
    }
}
