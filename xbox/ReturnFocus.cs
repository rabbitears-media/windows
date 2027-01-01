using RabbitEars.Core;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace RabbitEars.Xbox;

/// <summary>
/// Remembers where focus and scroll stood on a screen left, and puts them back once it shows again
/// and has laid out, as the page is made anew on every visit: the item of a list by its key, else a
/// control by its place among the screen's controls outside lists. Focus away from the screen, as
/// on the tab bar, keeps only the scroll.
/// </summary>
internal static class ReturnFocus
{
    // Layout passes to wait for the item's container before leaving focus to the page.
    private const int Passes = 20;
    private static readonly BackFocus Memory = new();

    public static void Remember(ScreenPage page)
    {
        if (page.Screen is not { } screen) return;
        var offsets = Descendants(page, true).OfType<ScrollViewer>().Select(s => (s.HorizontalOffset, s.VerticalOffset)).ToList();
        var focused = FocusManager.GetFocusedElement() as DependencyObject;
        if (focused is not null && ContainerOf(focused, page) is { } item && ItemsControl.ItemsControlFromItemContainer(item) is ListViewBase list)
        {
            var at = Descendants(page, true).OfType<ListViewBase>().ToList().IndexOf(list);
            Memory.Remember(screen, new FocusPlace(at, BackFocus.KeyOf(list.ItemFromContainer(item)), list.IndexFromContainer(item), offsets));
        }
        else Memory.Remember(screen, new FocusPlace(null, null, focused is Control control ? Controls(page).IndexOf(control) : -1, offsets));
    }

    public static void Restore(Page page, ScreenViewModel screen)
    {
        if (Memory.Take(screen) is { } place) _ = new Restoring(page, screen, place);
    }

    // The list item holding focused, if any, below page; null when focused is outside page.
    private static SelectorItem? ContainerOf(DependencyObject focused, Page page)
    {
        SelectorItem? item = null;
        for (var at = focused; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at == page) return item;
            item ??= at as SelectorItem;
        }
        return null;
    }

    private static List<Control> Controls(Page page) =>
        [.. Descendants(page, false).OfType<Control>().Where(c => c.IsTabStop && c.IsEnabled && c is not ListViewBase)];

    // What shows below root, in tree order; a collapsed element's are left out, and a list's too unless intoLists.
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root, bool intoLists)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { Visibility: Visibility.Collapsed }) continue;
            yield return child;
            if (!intoLists && child is ListViewBase) continue;
            foreach (var below in Descendants(child, intoLists)) yield return below;
        }
    }

    // Held alive by its subscriptions to the page, which it drops once focus is placed or the page goes.
    private sealed class Restoring
    {
        private readonly Page page;
        private readonly ScreenViewModel screen;
        private readonly FocusPlace place;
        private bool scrolled;
        private int passes;

        public Restoring(Page page, ScreenViewModel screen, FocusPlace place)
        {
            (this.page, this.screen, this.place) = (page, screen, place);
            page.Loaded += Begin;
            page.Unloaded += Stop;
        }

        private void Begin(object sender, RoutedEventArgs e)
        {
            page.Loaded -= Begin;
            page.LayoutUpdated += Try;
        }

        // The offsets first; focus a pass later, once what shows at them is made.
        private void Try(object? sender, object e)
        {
            if (screen.IsLoading) return;
            if (!scrolled)
            {
                scrolled = true;
                var scrollers = Descendants(page, true).OfType<ScrollViewer>().ToList();
                for (var i = 0; i < scrollers.Count && i < place.Offsets.Count; i++)
                    scrollers[i].ChangeView(place.Offsets[i].X, place.Offsets[i].Y, null, true);
                return;
            }
            if (++passes > Passes || Focus()) Done();
        }

        private bool Focus()
        {
            if (place.List is not { } at)
                return place.Index < 0 || (Controls(page) is var controls && place.Index < controls.Count && controls[place.Index].Focus(FocusState.Programmatic));
            if (Descendants(page, true).OfType<ListViewBase>().ElementAtOrDefault(at) is not { } list || BackFocus.IndexIn(list.Items.ToList(), place) is not { } index)
                return false;
            if (list.ContainerFromIndex(index) is Control item) return item.Focus(FocusState.Programmatic);
            list.ScrollIntoView(list.Items[index]);
            return false;
        }

        private void Stop(object sender, RoutedEventArgs e) => Done();

        private void Done()
        {
            page.Loaded -= Begin;
            page.Unloaded -= Stop;
            page.LayoutUpdated -= Try;
        }
    }
}
