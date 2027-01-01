using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core;

namespace RabbitEars.Desktop;

/// <summary>
/// <c>local:PosterFill.On="True"</c> on a wrapping GridView of cards: the cards grow to fill each row, as
/// macOS's adaptive grid does, each at least <see cref="Least"/> wide with <see cref="Gap"/> between them.
/// Each card's margin takes the gap to its right, so the list's right padding is the page's less the gap.
/// </summary>
public static class PosterFill
{
    private const double Least = 120;
    private const double Gap = 14;

    /// <summary>The title and subtitle lines under a card's art.</summary>
    private const double Captions = 46;

    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(PosterFill), new PropertyMetadata(false, OnChanged));

    /// <summary>The width of one card's place in the list, margin included; 0 until the list is laid out.</summary>
    private static readonly DependencyProperty SlotProperty = DependencyProperty.RegisterAttached(
        "Slot", typeof(double), typeof(PosterFill), new PropertyMetadata(0.0));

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
        var slot = Math.Floor(panel.ActualWidth / Math.Max(1, Math.Floor(panel.ActualWidth / (Least + Gap))));
        if (slot == (double)list.GetValue(SlotProperty)) return;
        list.SetValue(SlotProperty, slot);
        panel.ItemWidth = slot;
        // The tallest shape, so a row of shorter cards keeps its place.
        panel.ItemHeight = Height(slot - Gap, CardShape.Poster) + Gap;
        foreach (var container in panel.Children.OfType<FrameworkElement>()) Fit(list, container, list.ItemFromContainer(container));
    }

    private static void Realized(ListViewBase list, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue) Fit(list, args.ItemContainer, args.Item);
    }

    private static void Fit(ListViewBase list, FrameworkElement container, object? item)
    {
        var slot = (double)list.GetValue(SlotProperty);
        if (slot <= 0 || item is not Card card) return;
        container.Width = slot - Gap;
        container.Height = Height(container.Width, card.Shape);
        container.Margin = new Thickness(0, 0, Gap, Gap);
        container.VerticalAlignment = VerticalAlignment.Top;
    }

    private static double Height(double width, CardShape shape) => Captions + shape switch
    {
        CardShape.Poster => width * 3 / 2,
        CardShape.Landscape => width * 9 / 16,
        _ => width,
    };
}
