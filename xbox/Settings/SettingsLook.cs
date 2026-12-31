using RabbitEars.Core.Settings;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace RabbitEars.Xbox;

/// <summary>x:Bind functions for the Settings sub-pages' row templates, which cannot reach their page.</summary>
public static class SettingsLook
{
    /// <summary>The word that marks an adult who has not joined yet; nothing for one who has.</summary>
    public static string Invited(bool invited) => invited ? HouseholdSettingsViewModel.InvitedText : "";

    /// <summary>The newest changelog day in full color, older ones dimmer.</summary>
    public static Brush Day(bool newest) => (Brush)Application.Current.Resources[newest ? "TextBrush" : "SubtleTextBrush"];
}
