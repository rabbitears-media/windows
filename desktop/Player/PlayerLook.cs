using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace RabbitEars.Desktop;

/// <summary>What the player and music pages bind that a view model holds only as data: x:Bind functions.</summary>
public static class PlayerLook
{
    public static bool Busy(bool loading, bool buffering) => loading || buffering;

    /// <summary>The pill, or "Adjusting…" while a change the viewer asked for is under way.</summary>
    public static string Pill(string pill, bool adjusting) => adjusting ? "Adjusting…" : pill;

    /// <summary>Green while the file plays directly.</summary>
    public static Brush PillBrush(bool directPlay) => directPlay
        ? new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0x30, 0xD1, 0x58))
        : (Brush)Application.Current.Resources["TextBrush"];

    public static string Seconds(int seconds) => seconds.ToString(CultureInfo.InvariantCulture);

    public static string PlayGlyph(bool playing) => playing ? "\uE769" : "\uE768";

    public static string PlayName(bool playing) => playing ? "Pause" : "Play";

    public static string VolumeGlyph(bool muted) => muted ? "\uE74F" : "\uE767";

    public static string MuteName(bool muted) => muted ? "Unmute" : "Mute";

    /// <summary>A rung the network does not allow shows dimmed.</summary>
    public static double Dim(bool blocked) => blocked ? 0.4 : 1;

    /// <summary>Skip Intro shows while the playhead is in a segment, unless Up next has taken its place.</summary>
    public static Visibility SkipShown(string? label, bool upNext) =>
        !string.IsNullOrEmpty(label) && !upNext ? Visibility.Visible : Visibility.Collapsed;
}
