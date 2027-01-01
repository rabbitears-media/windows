using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>What the station pages bind that a view model holds only as data: x:Bind functions.</summary>
public static class StationLook
{
    private static readonly Brush Gold = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xF2, 0xB3, 0x3D));
    private static readonly Brush Ink = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xF5, 0xF5, 0xF7));
    private static readonly Brush Subtle = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xA1, 0xA1, 0xA6));

    /// <summary>A tile with no artwork shows the station's name in its place.</summary>
    public static Visibility NoArt(string? artwork) => string.IsNullOrEmpty(artwork) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The station page's image: square for music, else 16:9; 140 high either way.</summary>
    public static double ImageWidth(bool isMusic) => isMusic ? 140 : 250;

    /// <summary>A tile's width, and its art's height: square for music, else 16:9.</summary>
    public static double TileWidth(bool isMusic) => isMusic ? 154 : 224;

    public static double ArtHeight(bool isMusic) => isMusic ? 154 : 126;

    /// <summary>An artwork choice, 80 wide: a backdrop is 16:9, a poster 2:3.</summary>
    public static double ThumbHeight(ArtworkKind kind) => kind == ArtworkKind.Backdrop ? 45 : 120;

    /// <summary>A tile's caption is up to two lines; line 0 is what is on, line 1 what is next.</summary>
    public static string Line(string? subtitle, int line) => subtitle?.Split('\n').ElementAtOrDefault(line) ?? "";

    public static Visibility HasLine(string? subtitle, int line) => Show.Text(Line(subtitle, line));

    public static Visibility CanRemoveImage(bool canEdit, string? imageUrl) => Show.If(canEdit && !string.IsNullOrEmpty(imageUrl));

    /// <summary>A section with no stations says so.</summary>
    public static Visibility Empty(int count) => Show.If(count == 0);

    /// <summary>The program on now is gold; one that has played is dim.</summary>
    public static Brush TimeBrush(bool isOnNow) => isOnNow ? Gold : Subtle;

    public static Brush TitleBrush(bool isOnNow, bool isPast) => isOnNow ? Gold : isPast ? Subtle : Ink;

    public static bool Not(bool value) => !value;

    /// <summary>Add to station's list shows until an edition or the reschedule is asked, or the add is done.</summary>
    public static Visibility ChoosesStation(bool asksEdition, bool asksReschedule, bool done) => Show.If(!asksEdition && !asksReschedule && !done);

    /// <summary>The editor's form shows once its station is read; a failed read must not leave a form whose Save would overwrite it.</summary>
    public static Visibility FormShown(bool loading, string? error) =>
        loading || !string.IsNullOrEmpty(error) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The position of the kind among the choices, for the segmented kind picker.</summary>
    public static int KindIndex(IReadOnlyList<Choice<PlaylistKind>> choices, PlaylistKind value) =>
        choices.ToList().FindIndex(c => c.Value == value);

    public static Choice<StationOrder>? PickOrder(IReadOnlyList<Choice<StationOrder>> choices, StationOrder value) =>
        choices.FirstOrDefault(c => c.Value == value);

    public static Choice<StationInput_visibility>? PickVisibility(IReadOnlyList<Choice<StationInput_visibility>> choices, StationInput_visibility value) =>
        choices.FirstOrDefault(c => c.Value == value);

    public static Choice<StationTiming>? PickTiming(IReadOnlyList<Choice<StationTiming>> choices, StationTiming value) =>
        choices.FirstOrDefault(c => c.Value == value);
}
