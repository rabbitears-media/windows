using RabbitEars.Core.Settings;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace RabbitEars.Xbox;

/// <summary>x:Bind functions for the Settings sub-pages' row templates, which cannot reach their page.</summary>
public static class SettingsLook
{
    /// <summary>The word that marks an adult who has not joined yet; nothing for one who has.</summary>
    public static string Invited(bool invited) => invited ? HouseholdSettingsViewModel.InvitedText : "";

    /// <summary>A Settings line's box, or a choice's check; nothing for a line that has neither.</summary>
    public static string Mark(bool? checkedMark, bool box) =>
        box ? (checkedMark == true ? "\uE73A" : "\uE739") : checkedMark == true ? "\uE73E" : "";

    /// <summary>A color line's disc; none without a color.</summary>
    public static Brush? Swatch(string? hex) => hex is null ? null : SessionLook.Tile(hex);

    /// <summary>A line or panel out of reach, dimmed.</summary>
    public static double Faint(bool shown) => shown ? 1 : 0.5;

    /// <summary>The newest changelog day in full color, older ones dimmer.</summary>
    public static Brush Day(bool newest) => (Brush)Application.Current.Resources[newest ? "TextBrush" : "SubtleTextBrush"];
}
