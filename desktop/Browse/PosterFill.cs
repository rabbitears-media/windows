using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;

namespace RabbitEars.Desktop;

/// <summary>
/// <c>local:PosterFill.On="True"</c> on a wrapping GridView of cards, or of playlist or station tiles: the
/// cards grow to fill each row, as macOS's adaptive grid does, each at least <see cref="Sizing.Least"/> wide
/// with <see cref="Gap"/> between them. Each card's margin takes the gap to its right, so the list's right
/// padding is the page's less the gap.
/// </summary>
public static class PosterFill
{
    private const double Gap = 14;

    /// <summary>The least width of a card and the height of the lines under its art, which a list's kind of card sets.</summary>
    private readonly record struct Sizing(double Least, double Captions);

    private static Sizing SizingOf(object? item) => item switch
    {
        PlaylistTile => new(123, 70),
        StationTile { IsMusic: true } => new(150, 58),
        StationTile => new(220, 58),
        _ => new(120, 46),
    };

    private static Card? CardOf(object? item) => item switch
    {
        Card card => card,
        PlaylistTile tile => tile.Card,
        StationTile tile => tile.Card,
        _ => null,
    };

    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(PosterFill), new PropertyMetadata(false, OnChanged));

    /// <summary>The width of one card's place in the list, margin included; 0 until the list is laid out.</summary>
    private static readonly DependencyProperty SlotProperty = DependencyProperty.RegisterAttached(
        "Slot", typeof(double), typeof(PosterFill), new PropertyMetadata(0.0));

    /// <summary>The sizing the slot was worked out for, which the list's first card sets.</summary>
    private static readonly DependencyProperty SizedProperty = DependencyProperty.RegisterAttached(
        "Sized", typeof(object), typeof(PosterFill), new PropertyMetadata(null));

    public static bool GetOn(ListViewBase list) => (bool)list.GetValue(OnProperty);

    public static void SetOn(ListViewBase list, bool value) => list.SetValue(OnProperty, value);

    private static void OnChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        var list = (ListViewBase)o;
        list.Loaded -= Attach;
        list.SizeChanged -= Attach;
        list.ContainerContentChanging -= Realized;
        if (e.NewValue is not true) return;
        list.Loaded += Attach;
        list.SizeChanged += Attach;
        list.ContainerContentChanging += Realized;
    }

    // A list hidden when it loaded has no panel yet; its first size finds it.
    private static void Attach(object sender, RoutedEventArgs e)
    {
        var list = (ListViewBase)sender;
        if (list.ItemsPanelRoot is not ItemsWrapGrid panel || ReferenceEquals(panel.Tag, list)) return;
        panel.Tag = list;
        panel.SizeChanged += Resize;
        Resize(panel, null);
    }

    private static void Resize(object sender, SizeChangedEventArgs? e)
    {
        var panel = (ItemsWrapGrid)sender;
        var list = (ListViewBase)panel.Tag!;
        if (panel.ActualWidth <= 0) return;
        var first = list.Items.Count > 0 ? list.Items[0] : null;
        var sizing = SizingOf(first);
        var slot = Math.Floor(panel.ActualWidth / Math.Max(1, Math.Floor(panel.ActualWidth / (sizing.Least + Gap))));
        if (slot == (double)list.GetValue(SlotProperty) && Equals(sizing, list.GetValue(SizedProperty))) return;
        list.SetValue(SlotProperty, slot);
        list.SetValue(SizedProperty, sizing);
        panel.ItemWidth = slot;
        // The tallest shape, so a row of shorter cards keeps its place; a list of tiles holds one.
        panel.ItemHeight = Height(slot - Gap, (first is PlaylistTile or StationTile) ? CardOf(first)!.Shape : CardShape.Poster, sizing.Captions) + Gap;
        foreach (var container in panel.Children.OfType<FrameworkElement>()) Fit(list, container, list.ItemFromContainer(container));
    }

    private static void Realized(ListViewBase list, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue) return;
        // The first card tells what kind the list holds, which may come after the list is laid out.
        if (args.ItemIndex == 0 && list.ItemsPanelRoot is ItemsWrapGrid panel && panel.Tag is not null) Resize(panel, null);
        Fit(list, args.ItemContainer, args.Item);
    }

    private static void Fit(ListViewBase list, FrameworkElement container, object? item)
    {
        var slot = (double)list.GetValue(SlotProperty);
        if (slot <= 0 || CardOf(item) is not { } card) return;
        container.Width = slot - Gap;
        container.Height = Height(container.Width, card.Shape, SizingOf(item).Captions);
        container.Margin = new Thickness(0, 0, Gap, Gap);
        container.VerticalAlignment = VerticalAlignment.Top;
    }

    private static double Height(double width, CardShape shape, double captions) => captions + shape switch
    {
        CardShape.Poster => width * 3 / 2,
        CardShape.Landscape => width * 9 / 16,
        _ => width,
    };
}
