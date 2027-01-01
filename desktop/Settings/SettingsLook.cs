using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace RabbitEars.Desktop;

/// <summary>x:Bind functions for the Settings pages' row templates, which cannot reach their page.</summary>
public static class SettingsLook
{
    /// <summary>The newest changelog day in full color, older ones dimmer.</summary>
    public static Brush Day(bool newest) => (Brush)Application.Current.Resources[newest ? "TextBrush" : "SubtleTextBrush"];

    /// <summary>A row's "…" menu button, as a screen reader names it.</summary>
    public static string MoreFor(string name) => $"More for {name}";
}
