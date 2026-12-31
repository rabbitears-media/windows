#if UWP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
#endif
using RabbitEars.Core;
using RabbitEars.Core.Format;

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
