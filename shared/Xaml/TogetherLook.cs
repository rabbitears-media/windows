#if UWP
using Windows.UI.Xaml;
#else
using Microsoft.UI.Xaml;
#endif
using RabbitEars.Core.Together;

namespace RabbitEars.Ui;

/// <summary>x:Bind functions for what Watch Together changes on a details page and in the player.</summary>
public static class TogetherLook
{
    /// <summary>A details control shown while shown, but not while this device is in a Watch Together (Start over, the edition).</summary>
    public static Visibility Alone(bool shown, bool inSync) => Show.If(shown && !inSync);

    /// <summary>Shown while there is text, unless hidden: the in-sync chip outside the lobby, a member's notice outside the waiting card.</summary>
    public static Visibility TextUnless(string? text, bool hidden) => Show.If(!string.IsNullOrEmpty(text) && !hidden);

    /// <summary>A Play button's label: Play Together while in one, else label.</summary>
    public static string PlayLabel(bool inSync, string label) => inSync ? TogetherText.PlayTogether : label;

    /// <summary>A device the waiting card waits for that does not answer is drawn faint.</summary>
    public static double Faint(bool dimmed) => dimmed ? 0.45 : 1;
}
