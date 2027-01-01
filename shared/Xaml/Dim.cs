#if UWP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
#endif

namespace RabbitEars.Ui;

/// <summary>
/// <c>ui:Dim.Key</c> on a card's art or a row fades it while the app says its title fades, as a
/// title nothing of which plays from the device does until the server answers. <c>ui:Dim.Mark</c> on a
/// downloaded mark, collapsed by default, shows it with its label while the app says the title or
/// list is downloaded. Nothing changes in an app that never calls <see cref="Use"/>.
/// </summary>
public static class Dim
{
    private static readonly List<WeakReference<UIElement>> Shown = new();
    private static Func<Guid, bool>? dims;
    private static Func<Guid, string?>? marks;

    /// <summary>The id of the title, a Guid or its text.</summary>
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(object), typeof(Dim), new PropertyMetadata(null, (o, _) => Track((UIElement)o)));

    public static object? GetKey(UIElement element) => element.GetValue(KeyProperty);

    public static void SetKey(UIElement element, object? value) => element.SetValue(KeyProperty, value);

    /// <summary>The id of what the mark is for, a Guid or its text.</summary>
    public static readonly DependencyProperty MarkProperty = DependencyProperty.RegisterAttached(
        "Mark", typeof(object), typeof(Dim), new PropertyMetadata(null, (o, _) => Track((UIElement)o)));

    public static object? GetMark(UIElement element) => element.GetValue(MarkProperty);

    public static void SetMark(UIElement element, object? value) => element.SetValue(MarkProperty, value);

    /// <summary>
    /// Which titles fade, and the label of each downloaded mark (null for none), set once at launch;
    /// <see cref="Refresh"/> applies a change to everything shown.
    /// </summary>
    public static void Use(Func<Guid, bool> dimmed, Func<Guid, string?> marked) => (dims, marks) = (dimmed, marked);

    public static void Refresh()
    {
        Shown.RemoveAll(r => !r.TryGetTarget(out _));
        foreach (var shown in Shown)
            if (shown.TryGetTarget(out var element)) Apply(element);
    }

    private static void Track(UIElement element)
    {
        if (dims is null) return;
        if (!Shown.Any(r => r.TryGetTarget(out var e) && e == element))
        {
            if (Shown.Count > 512) Shown.RemoveAll(r => !r.TryGetTarget(out _));
            Shown.Add(new WeakReference<UIElement>(element));
        }
        Apply(element);
    }

    private static void Apply(UIElement element)
    {
        if (GetKey(element) is { } key)
            element.Opacity = dims is { } dimmed && Guid.TryParse(key.ToString(), out var id) && dimmed(id) ? 0.35 : 1;
        // x:Bind sets a local value even when it is null, as a recycled row's with nothing to mark.
        if (element.ReadLocalValue(MarkProperty) != DependencyProperty.UnsetValue)
        {
            var label = marks is { } marked && Guid.TryParse(GetMark(element)?.ToString(), out var target) ? marked(target) : null;
            element.Visibility = label is null ? Visibility.Collapsed : Visibility.Visible;
            ToolTipService.SetToolTip(element, label);
            AutomationProperties.SetName(element, label ?? "");
        }
    }
}
