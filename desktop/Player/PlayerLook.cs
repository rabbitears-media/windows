using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace RabbitEars.Desktop;

/// <summary>What the player and music pages bind that a view model holds only as data: x:Bind functions.</summary>
public static class PlayerLook
{
    /// <summary>The pill, or "Adjusting…" while a change the viewer asked for is under way.</summary>
    public static string Pill(string pill, bool adjusting) => adjusting ? "Adjusting…" : pill;

    /// <summary>Green while the file plays directly.</summary>
    public static Brush PillBrush(bool directPlay) => directPlay
        ? new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0x5B, 0xD4, 0x7A))
        : (Brush)Application.Current.Resources["TextBrush"];

    public static string Seconds(int seconds) => seconds.ToString(CultureInfo.InvariantCulture);

    public static string SkipBackName(int seconds) => $"Back {Seconds(seconds)} seconds";

    public static string SkipForwardName(int seconds) => $"Forward {Seconds(seconds)} seconds";

    // The solid pause, E103; E769 draws two outlined bars.
    public static string PlayGlyph(bool playing) => playing ? "\uE103" : "\uE768";

    public static string PlayName(bool playing) => playing ? "Pause" : "Play";

    public static string VolumeGlyph(bool muted) => muted ? "\uE74F" : "\uE767";

    public static string MuteName(bool muted) => muted ? "Unmute" : "Mute";

    /// <summary>A member's notice shows a pause for "Helga paused" and the group for "Jason left".</summary>
    public static string NoticeGlyph(string? notice) => notice?.EndsWith(" left", StringComparison.Ordinal) == true ? "\uE716" : "\uE103";

    /// <summary>The station's line under its name, unless it is off the air and shows its identity instead.</summary>
    public static Visibility LineShown(string? line, bool offAir) => !string.IsNullOrEmpty(line) && !offAir ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Skip Intro shows while the playhead is in a segment, unless Up next has taken its place.</summary>
    public static Visibility SkipShown(string? label, bool upNext) =>
        !string.IsNullOrEmpty(label) && !upNext ? Visibility.Visible : Visibility.Collapsed;
}
