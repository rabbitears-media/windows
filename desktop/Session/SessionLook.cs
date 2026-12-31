using System.Globalization;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace RabbitEars.Desktop;

/// <summary>Brushes of the server's profile colors, for x:Bind.</summary>
public static class SessionLook
{
    /// <summary>The brush of a "#RRGGBB" color; the palette's first when it is not one.</summary>
    public static Brush Fill(string? hex)
    {
        var digits = hex?.TrimStart('#') ?? "";
        uint rgb;
        if (digits.Length != 6 || !uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb)) rgb = 0x3C4170;
        return new SolidColorBrush(Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }
}
