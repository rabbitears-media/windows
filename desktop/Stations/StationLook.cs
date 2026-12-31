using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;

namespace RabbitEars.Desktop;

/// <summary>What the station pages bind that a view model holds only as data: x:Bind functions.</summary>
public static class StationLook
{
    private static readonly Brush OnNowWash = new SolidColorBrush(ColorHelper.FromArgb(0x33, 0xF2, 0xB3, 0x3D));
    private static readonly Brush NoWash = new SolidColorBrush(ColorHelper.FromArgb(0, 0, 0, 0));

    /// <summary>True once the stations have been read and none of the four kinds has any.</summary>
    public static bool IsEmpty(int movies, int tv, int music, int youtube, bool loading, string? error) =>
        movies + tv + music + youtube == 0 && !loading && string.IsNullOrEmpty(error);

    /// <summary>A tile with no artwork shows the station's name in its place.</summary>
    public static Visibility NoArt(string? artwork) => string.IsNullOrEmpty(artwork) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The station page's image: square for music, else landscape; 180 high either way.</summary>
    public static double ImageWidth(bool isMusic) => isMusic ? 180 : 320;

    public static string Facts(string kind, string rating, string visibility, string order) =>
        $"{kind} · Rating: {rating} · {visibility} · {order}";

    /// <summary>The program on now is washed in gold.</summary>
    public static Brush RowWash(bool isOnNow) => isOnNow ? OnNowWash : NoWash;

    /// <summary>A program that has played is dimmed.</summary>
    public static double RowOpacity(bool isPast) => isPast ? 0.45 : 1.0;

    public static bool Not(bool value) => !value;

    /// <summary>The editor's form shows once its station is read; a failed read must not leave a form whose Save would overwrite it.</summary>
    public static Visibility FormShown(bool loading, string? error) =>
        loading || !string.IsNullOrEmpty(error) ? Visibility.Collapsed : Visibility.Visible;

    public static Choice<PlaylistKind>? PickKind(IReadOnlyList<Choice<PlaylistKind>> choices, PlaylistKind value) =>
        choices.FirstOrDefault(c => c.Value == value);

    public static Choice<StationOrder>? PickOrder(IReadOnlyList<Choice<StationOrder>> choices, StationOrder value) =>
        choices.FirstOrDefault(c => c.Value == value);

    public static Choice<StationInput_visibility>? PickVisibility(IReadOnlyList<Choice<StationInput_visibility>> choices, StationInput_visibility value) =>
        choices.FirstOrDefault(c => c.Value == value);

    public static Choice<StationTiming>? PickTiming(IReadOnlyList<Choice<StationTiming>> choices, StationTiming value) =>
        choices.FirstOrDefault(c => c.Value == value);
}
