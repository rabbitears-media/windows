#if UWP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
#endif

namespace RabbitEars.Ui;

/// <summary>Finds the item of a list that a routed event, such as ContextRequested, came from.</summary>
public static class ItemUnder
{
    /// <summary>The data item of the list container <paramref name="source"/> is in or is; null outside the list's items.</summary>
    public static object? Of(ListViewBase list, object? source)
    {
        var node = source as DependencyObject;
        while (node is not null && node != list)
        {
            if (node is SelectorItem container) return list.ItemFromContainer(container);
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
    }
}
