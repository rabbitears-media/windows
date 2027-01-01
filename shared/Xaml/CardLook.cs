using System.Globalization;
#if UWP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
#endif
using RabbitEars.Core;
using RabbitEars.Core.Format;
using Windows.UI;

namespace RabbitEars.Ui;

/// <summary>What the card template binds that a Card holds only as data.</summary>
public static class CardLook
{
    public static CornerRadius Corner(CardShape shape) => new(shape == CardShape.Circle ? 999 : 6);

    public static HorizontalAlignment Align(CardShape shape) =>
        shape == CardShape.Circle ? HorizontalAlignment.Center : HorizontalAlignment.Left;

    public static Visibility Partial(int watchStep) => WatchSteps.IsPartial(watchStep) ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Watched(int watchStep) => WatchSteps.IsWatched(watchStep) ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Shown(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility Badged(CardBadge? badge) => badge is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The brush of a badge's `#RRGGBB` color, or of a status chip's.</summary>
    public static Brush BadgeBrush(CardBadge? badge) => Tint(badge?.Color);

    public static Brush Tint(string? hex)
    {
        var digits = hex?.TrimStart('#') ?? "";
        var rgb = digits.Length == 6 && uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) ? value : 0x98989D;
        return new SolidColorBrush(Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }
}

/// <summary>Sizes each card's list container by its shape, from styles the app defines.</summary>
public sealed partial class CardSizes : StyleSelector
{
    public Style? Poster { get; set; }

    public Style? Landscape { get; set; }

    public Style? Square { get; set; }

    public Style? Circle { get; set; }

    protected override Style? SelectStyleCore(object item, DependencyObject container) => (item as Card)?.Shape switch
    {
        CardShape.Poster => Poster,
        CardShape.Landscape => Landscape,
        CardShape.Square => Square,
        CardShape.Circle => Circle,
        _ => null,
    };
}
