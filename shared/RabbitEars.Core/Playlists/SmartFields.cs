using RabbitEars.Api.Models;

namespace RabbitEars.Core.Playlists;

public enum SmartValueType { Text, Number, Boolean }

/// <summary>
/// What the rule editor offers: the fields the server's catalog has for a playlist of each kind, what
/// each compares against, and how each is called.
/// </summary>
public static class SmartFields
{
    private static readonly SmartField[] Own = [SmartField.Watched, SmartField.PlayCount, SmartField.Favorite];

    /// <summary>The fields a list of the kind may use, in picker order.</summary>
    public static IReadOnlyList<SmartField> Of(PlaylistKind kind) => kind switch
    {
        PlaylistKind.Movies =>
        [
            SmartField.Title, SmartField.Year, SmartField.Runtime, SmartField.ContentRating, SmartField.Genre, SmartField.Cast,
            SmartField.Director, SmartField.Hdr, SmartField.Uhd, .. Own,
        ],
        PlaylistKind.Tv =>
        [
            SmartField.Title, SmartField.Show, SmartField.Season, SmartField.Episode, SmartField.Year, SmartField.Runtime,
            SmartField.ContentRating, SmartField.Genre, SmartField.Cast, SmartField.Hdr, SmartField.Uhd, .. Own,
        ],
        PlaylistKind.Music =>
        [
            SmartField.Title, SmartField.Artist, SmartField.Album, SmartField.Year, SmartField.Genre, SmartField.Duration,
            SmartField.Explicit, SmartField.Lossless, SmartField.PlayCount, SmartField.Favorite, SmartField.Added,
            SmartField.Released, SmartField.LastPlayed, SmartField.Favorited,
        ],
        _ =>
        [
            SmartField.Title, SmartField.Channel, SmartField.Duration, .. Own, SmartField.Added, SmartField.Published,
            SmartField.LastPlayed, SmartField.Favorited,
        ],
    };

    public static SmartValueType TypeOf(SmartField field) => field switch
    {
        SmartField.Title or SmartField.ContentRating or SmartField.Genre or SmartField.Cast or SmartField.Director
            or SmartField.Show or SmartField.Artist or SmartField.Album or SmartField.Channel => SmartValueType.Text,
        SmartField.Hdr or SmartField.Uhd or SmartField.Watched or SmartField.Favorite or SmartField.Explicit
            or SmartField.Lossless => SmartValueType.Boolean,
        _ => SmartValueType.Number,
    };

    /// <summary>Read from the list owner's own plays and favorites, whoever the list is shared with.</summary>
    public static bool IsPersonal(SmartField field) =>
        field is SmartField.Watched or SmartField.PlayCount or SmartField.Favorite or SmartField.LastPlayed or SmartField.Favorited;

    public static string Label(SmartField field) => field switch
    {
        SmartField.Title => "Title",
        SmartField.Year => "Year",
        SmartField.Runtime => "Runtime",
        SmartField.ContentRating => "Content rating",
        SmartField.Genre => "Genre",
        SmartField.Cast => "Cast",
        SmartField.Director => "Director",
        SmartField.Hdr => "HDR",
        SmartField.Uhd => "4K",
        SmartField.Watched => "Watched",
        SmartField.PlayCount => "Plays",
        SmartField.Favorite => "Favorite",
        SmartField.Show => "Show",
        SmartField.Season => "Season",
        SmartField.Episode => "Episode",
        SmartField.Artist => "Artist",
        SmartField.Album => "Album",
        SmartField.Duration => "Duration",
        SmartField.Explicit => "Explicit",
        SmartField.Lossless => "Lossless",
        SmartField.Added => "Added",
        SmartField.Released => "Released",
        SmartField.LastPlayed => "Last played",
        SmartField.Favorited => "Favorited",
        SmartField.Channel => "Channel",
        _ => "Published",
    };

    /// <summary>Shown after a number's field; null for none.</summary>
    public static string? Unit(SmartField field) => field switch
    {
        SmartField.Runtime => "min",
        SmartField.Duration => "s",
        SmartField.Added or SmartField.Released or SmartField.LastPlayed or SmartField.Favorited or SmartField.Published => "days ago",
        _ => null,
    };

    /// <summary>Values a text field offers to fill in: the rating scale of the kind's titles.</summary>
    public static IReadOnlyList<string> Suggestions(SmartField field, PlaylistKind kind) =>
        field != SmartField.ContentRating ? []
        : kind == PlaylistKind.Tv ? ["TV-Y", "TV-Y7", "TV-G", "TV-PG", "TV-14", "TV-MA"]
        : ["G", "PG", "PG-13", "R", "NC-17"];

    public static IReadOnlyList<Choice<SmartOperator>> Operators(SmartField field) => TypeOf(field) switch
    {
        SmartValueType.Text =>
        [
            new(SmartOperator.Is, "is"), new(SmartOperator.IsNot, "is not"), new(SmartOperator.Contains, "contains"),
            new(SmartOperator.NotContains, "does not contain"), new(SmartOperator.StartsWith, "starts with"),
            new(SmartOperator.EndsWith, "ends with"),
        ],
        SmartValueType.Number =>
        [
            new(SmartOperator.Is, "="), new(SmartOperator.IsNot, "≠"), new(SmartOperator.Lt, "less than"),
            new(SmartOperator.Le, "at most"), new(SmartOperator.Gt, "more than"), new(SmartOperator.Ge, "at least"),
        ],
        _ => [new(SmartOperator.IsTrue, "Yes"), new(SmartOperator.IsFalse, "No")],
    };

    /// <summary>Ascending's label, then descending's.</summary>
    public static IReadOnlyList<string> Directions(SmartField field) =>
        Unit(field) == "days ago" ? ["most recent first", "least recent first"] : ["lowest first", "highest first"];
}
