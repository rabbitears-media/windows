#if UWP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
#endif
using RabbitEars.Core;

namespace RabbitEars.Ui;

/// <summary>
/// <c>ui:Paging.Of="{x:Bind ViewModel}"</c> on a GridView or ListView whose items an <see cref="IPaged"/>
/// view model reads a page at a time: the next page is asked for as the list realizes an item near its end.
/// </summary>
public static class Paging
{
    private const int Ahead = 20;

    public static readonly DependencyProperty OfProperty = DependencyProperty.RegisterAttached(
        "Of", typeof(object), typeof(Paging), new PropertyMetadata(null, OnChanged));

    public static object? GetOf(ListViewBase list) => list.GetValue(OfProperty);

    public static void SetOf(ListViewBase list, object? value) => list.SetValue(OfProperty, value);

    private static void OnChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        var list = (ListViewBase)o;
        list.ContainerContentChanging -= Realized;
        if (e.NewValue is IPaged) list.ContainerContentChanging += Realized;
    }

    private static void Realized(ListViewBase list, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && GetOf(list) is IPaged { HasMore: true } paged && args.ItemIndex >= list.Items.Count - Ahead)
            _ = paged.LoadMoreAsync();
    }
}
