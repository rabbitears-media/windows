#if UWP
using Windows.UI.Xaml;
#else
using Microsoft.UI.Xaml;
#endif

namespace RabbitEars.Ui;

/// <summary>
/// <c>ui:Dim.Key</c> on a card's art fades it while the app says its title fades, as a title
/// nothing of which plays from the device does until the server answers. Nothing fades in an app
/// that never calls <see cref="Use"/>.
/// </summary>
public static class Dim
{
    private static readonly List<WeakReference<UIElement>> Shown = new();
    private static Func<Guid, bool>? dims;

    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(Dim), new PropertyMetadata(null, (o, _) => Track((UIElement)o)));

    public static string? GetKey(UIElement element) => (string?)element.GetValue(KeyProperty);

    public static void SetKey(UIElement element, string? value) => element.SetValue(KeyProperty, value);

    /// <summary>Which titles fade, set once at launch; <see cref="Refresh"/> applies a change to every card shown.</summary>
    public static void Use(Func<Guid, bool> dimmed) => dims = dimmed;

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

    private static void Apply(UIElement element) =>
        element.Opacity = dims is { } dimmed && Guid.TryParse(GetKey(element), out var id) && dimmed(id) ? 0.35 : 1;
}
