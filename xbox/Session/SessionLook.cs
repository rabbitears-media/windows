using System.Globalization;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace RabbitEars.Xbox;

/// <summary>x:Bind functions for what the root pages and Settings draw from view-model values.</summary>
public static class SessionLook
{
    private static readonly Color Fallback = Color.FromArgb(0xFF, 0x3C, 0x41, 0x70);

    /// <summary>A profile's or palette color, `#RRGGBB`, as a brush.</summary>
    public static Brush Tile(string hex) => new SolidColorBrush(Rgb(hex) ?? Fallback);

    public static string Shown(bool shown) => shown ? "Shown" : "Hidden";

    /// <summary>The dot of a PIN's digits at index, 1 to 4: gold once typed.</summary>
    public static Brush Dot(int typed, int index) =>
        index <= typed ? (Brush)Application.Current.Resources["GoldBrush"] : new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));

    private static Color? Rgb(string hex) =>
        hex.Length == 7 && hex[0] == '#' && int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : null;
}
