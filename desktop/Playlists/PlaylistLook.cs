using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using RabbitEars.Api.Models;
using RabbitEars.Core;
using RabbitEars.Core.Playlists;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>What the playlist pages and dialogs bind that a view model holds only as data: x:Bind functions.</summary>
public static class PlaylistLook
{
    private static SolidColorBrush? gold;
    private static SolidColorBrush? text;

    public static Visibility Several(int count) => Show.If(count > 1);

    public static Visibility Both(bool first, bool second) => Show.If(first && second);

    /// <summary>A playlist's More shows while it has a row: Watch Together, the adds, or its owner's.</summary>
    public static Visibility More(bool canOpen, AddTarget? adds, bool manage) => Show.If(canOpen || manage || (AddMenu.IsAdult && adds is not null));

    /// <summary>The owner's rows follow a divider when rows show above them.</summary>
    public static Visibility OwnerBreak(bool canOpen, AddTarget? adds, bool manage) => Show.If(manage && (canOpen || (AddMenu.IsAdult && adds is not null)));

    public static double TileWidth(CardShape shape) => shape == CardShape.Landscape ? 260 : 150;

    public static double ArtHeight(CardShape shape) => shape switch
    {
        CardShape.Poster => 225,
        CardShape.Landscape => 146,
        _ => 150,
    };

    public static double ThumbWidth(CardShape shape) => shape switch
    {
        CardShape.Landscape => 64,
        CardShape.Poster => 40,
        _ => 48,
    };

    public static double ThumbHeight(CardShape shape) => shape switch
    {
        CardShape.Landscape => 36,
        CardShape.Poster => 60,
        _ => 48,
    };

    public static double HeaderArtWidth(PlaylistKind? kind) => kind == PlaylistKind.Youtube ? 240 : 150;

    public static double HeaderArtHeight(PlaylistKind? kind) => kind switch
    {
        PlaylistKind.Youtube => 135,
        PlaylistKind.Music => 150,
        _ => 225,
    };

    /// <summary>The current entry's title is gold, as the app's accent.</summary>
    public static Brush TitleBrush(bool current) => current
        ? gold ??= new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xF2, 0xB3, 0x3D))
        : text ??= new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xF5, 0xF5, 0xF7));

    /// <summary>The circle behind an initial: the profile's "#RRGGBB", else a neutral gray.</summary>
    public static Brush AvatarFill(string? color) => new SolidColorBrush(
        color is { Length: 7 } && color[0] == '#' && int.TryParse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? ColorHelper.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : ColorHelper.FromArgb(0xFF, 0x2C, 0x2C, 0x2E));

    public static Choice<PlaylistShareAccess?>? AccessOf(IReadOnlyList<Choice<PlaylistShareAccess?>> choices, PlaylistShareAccess? access) =>
        choices.FirstOrDefault(c => c.Value == access);

    // The rule editor.

    /// <summary>Waiting for an existing list's rules.</summary>
    public static bool IsReading(bool ready, string? error) => !ready && string.IsNullOrEmpty(error);

    public static Visibility Reading(bool ready, string? error) => Show.If(IsReading(ready, error));

    public static bool Editable(bool ready, bool busy) => ready && !busy;

    public static IReadOnlyList<Choice<SmartMatch>> MatchChoices { get; } = [new(SmartMatch.All, "all"), new(SmartMatch.Any, "any")];

    public static Choice<SmartMatch>? MatchOf(SmartMatch match) => MatchChoices.FirstOrDefault(c => c.Value == match);

    private static readonly Dictionary<PlaylistKind, IReadOnlyList<Choice<SmartField>>> FieldsByKind = [];

    /// <summary>The fields a condition of a list of this kind may name; one list per kind, so a selection finds its choice.</summary>
    public static IReadOnlyList<Choice<SmartField>> FieldChoices(PlaylistKind kind)
    {
        if (!FieldsByKind.TryGetValue(kind, out var choices))
        {
            choices = [.. SmartFields.Of(kind).Select(f => new Choice<SmartField>(f, SmartFields.Label(f)))];
            FieldsByKind[kind] = choices;
        }
        return choices;
    }

    public static Choice<SmartField>? FieldOf(PlaylistKind kind, SmartField field) => FieldChoices(kind).FirstOrDefault(c => c.Value == field);

    // One operator list per value type, each in its own picker: a row shows the one its field's type needs, and none is ever re-filled.
    public static IReadOnlyList<Choice<SmartOperator>> TextOperators { get; } = SmartFields.Operators(SmartField.Title);

    public static IReadOnlyList<Choice<SmartOperator>> NumberOperators { get; } = SmartFields.Operators(SmartField.Year);

    public static IReadOnlyList<Choice<SmartOperator>> BooleanOperators { get; } = SmartFields.Operators(SmartField.Hdr);

    public static Choice<SmartOperator>? TextOperatorOf(SmartOperator op) => TextOperators.FirstOrDefault(c => c.Value == op);

    public static Choice<SmartOperator>? NumberOperatorOf(SmartOperator op) => NumberOperators.FirstOrDefault(c => c.Value == op);

    public static Choice<SmartOperator>? BooleanOperatorOf(SmartOperator op) => BooleanOperators.FirstOrDefault(c => c.Value == op);

    public static Visibility IsText(SmartValueType type) => Show.If(type == SmartValueType.Text);

    public static Visibility IsNumber(SmartValueType type) => Show.If(type == SmartValueType.Number);

    public static Visibility IsBoolean(SmartValueType type) => Show.If(type == SmartValueType.Boolean);

    public static Visibility HasValue(SmartValueType type) => Show.If(type != SmartValueType.Boolean);

    public static string ValueHint(SmartValueType type) => type == SmartValueType.Number ? "Number" : "Value";

    public static Choice<SmartField?>? OrderOf(IReadOnlyList<Choice<SmartField?>> choices, SmartField? field) =>
        choices.FirstOrDefault(c => c.Value == field);

    public static int DirectionIndex(bool descending) => descending ? 1 : 0;

    /// <summary>The label of the ascending (0) or descending (1) direction of the order field.</summary>
    public static string DirectionLabel(IReadOnlyList<string> directions, int index) => index < directions.Count ? directions[index] : "";
}
