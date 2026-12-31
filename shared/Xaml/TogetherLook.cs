#if UWP
using Windows.UI.Xaml;
#else
using Microsoft.UI.Xaml;
#endif

namespace RabbitEars.Ui;

/// <summary>x:Bind functions for what Watch Together changes on a details page and in the player.</summary>
public static class TogetherLook
{
    /// <summary>A details control shown while shown, but not while this device is in a Watch Together (Start over, the edition).</summary>
    public static Visibility Alone(bool shown, bool inSync) => Show.If(shown && !inSync);

    /// <summary>The in-sync chip: once in one, outside its lobby.</summary>
    public static Visibility Chip(string? syncLabel, bool inLobby) => Show.If(!string.IsNullOrEmpty(syncLabel) && !inLobby);

    /// <summary>A device the waiting card waits for that does not answer is drawn faint.</summary>
    public static double Faint(bool dimmed) => dimmed ? 0.45 : 1;
}
