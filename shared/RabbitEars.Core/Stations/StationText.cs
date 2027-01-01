using System.Globalization;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Stations;

/// <summary>
/// The words on a station's tile, page and editor, as the Apple clients say them. Times are the
/// device's own (<c>zone</c>); the server's clock decided them.
/// </summary>
public static class StationText
{
    public const string RescheduleQuestion = "Reschedule now?";

    public const string RescheduleAnswers =
        "Now: what is on finishes, then the new schedule starts. Later: what is scheduled plays out, and the change follows as the schedule is extended.";

    /// <summary>A movie by its title, an episode by its show and code, a song by its title and artist, a video by its title.</summary>
    public static string Title(StationProgram program)
    {
        if (program.Song is { } song) return $"{song.Title} · {song.ArtistName}";
        if (program.Video is { } video) return video.Title ?? "";
        if (program.Item is not { } item) return "";
        if (program.Show is { } show) return $"{Titles.Title(show)} · {Titles.EpisodeCode(item)}";
        return Named(Titles.Title(item), program.EditionName);
    }

    /// <summary>A title followed by its edition when the server names one.</summary>
    public static string Named(string title, string? edition) => string.IsNullOrEmpty(edition) ? title : $"{title} · {edition}";

    /// <summary>"4:00 PM".</summary>
    public static string Time(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("h:mm tt", CultureInfo.InvariantCulture);

    /// <summary>The tile's caption: what is on and next, what is next, or when it is back.</summary>
    public static IReadOnlyList<string> Lines(StationOnAir onAir, PlaylistKind? kind, TimeZoneInfo zone, DateTimeOffset now) =>
        onAir.Status == StationStatus.On_air
            ? [.. new[] { onAir.Now is { } on ? $"On now: {Title(on)}" : null, Next(onAir, kind, zone) }.OfType<string>()]
            : [Waiting(onAir, zone, now)];

    /// <summary>"Next: Salt and Ember at 4:00 PM"; a song has no time, since songs run back to back, nor has a program the server gave none.</summary>
    public static string? Next(StationOnAir onAir, PlaylistKind? kind, TimeZoneInfo zone) =>
        onAir.Next is not { } next ? null
        : kind == PlaylistKind.Music || next.StartsAt is not { } at ? $"Next: {Title(next)}"
        : $"Next: {Title(next)} at {Time(at, zone)}";

    /// <summary>What shows when nothing plays: what is next and when between programs, when the station is back off schedule.</summary>
    public static string Waiting(StationOnAir onAir, TimeZoneInfo zone, DateTimeOffset now)
    {
        if (onAir.Next is not { StartsAt: { } starts } next) return "Off the air";
        if (onAir.Status != StationStatus.Off_schedule) return $"Up next at {Time(starts, zone)}: {Title(next)}";
        var (day, today) = (TimeZoneInfo.ConvertTime(starts, zone), TimeZoneInfo.ConvertTime(now, zone));
        var name = day.Date == today.Date ? "today" : day.ToString("dddd", CultureInfo.InvariantCulture);
        return $"Back {name} at {Time(starts, zone)}";
    }

    /// <summary>The page's lines: "On now: X, 40m left." then "Next: Y at 4:00 PM." under it.</summary>
    public static string Summary(StationOnAir onAir, PlaylistKind kind, TimeZoneInfo zone, DateTimeOffset now)
    {
        if (onAir.Status != StationStatus.On_air || onAir.Now is not { } playing) return Waiting(onAir, zone, now) + ".";
        var left = Math.Max(0, (long)((playing.EndsAt ?? now) - now).TotalMilliseconds);
        var line = $"On now: {Title(playing)}, {TimeText.Left(left)}.";
        return Next(onAir, kind, zone) is { } next ? $"{line}\n{next}." : line;
    }

    /// <summary>Home's On now tile: the station's name behind its kind, as "Movies: Marvel".</summary>
    public static string OnNowName(Station station) => station.Kind is { } kind ? $"{Plural(kind)}: {station.Name}" : station.Name ?? "";

    /// <summary>How far through the program on, 0 to 1, as the server answered; null with no program or length.</summary>
    public static double? OnNowFraction(StationOnAir onAir) =>
        onAir.Now?.DurationMs is > 0 and var length && onAir.PositionMs is { } position ? Math.Min(1.0, (double)position / length) : null;

    /// <summary>"Movies", "TV", "Music", "YouTube".</summary>
    public static string Plural(PlaylistKind kind) => kind switch
    {
        PlaylistKind.Movies => "Movies",
        PlaylistKind.Tv => "TV",
        PlaylistKind.Music => "Music",
        _ => "YouTube",
    };

    /// <summary>Where tuning in goes: a music station plays in the music player and shows on Now playing, any other in the full-window player.</summary>
    public static Route TuneIn(Guid station, bool music) => music ? new NowPlayingRoute(station) : new StationPlayerRoute(station);

    /// <summary>"Movies station"; "Station" for a kind this client does not know.</summary>
    public static string Kind(PlaylistKind? kind) => kind is { } k ? Plural(k) + " station" : "Station";

    public static string Timing(StationTiming? timing) => timing switch
    {
        StationTiming.Continuous => "Back to back",
        StationTiming.Half_hour => "On the hour or half hour",
        StationTiming.Hour => "On the hour",
        _ => "",
    };

    /// <summary>The timing as the server names it, in its own refusals.</summary>
    public static string TimingName(StationTiming timing) => timing switch
    {
        StationTiming.Continuous => "continuous",
        StationTiming.Half_hour => "half_hour",
        _ => "hour",
    };

    public static string Visibility(StationVisibility? visibility) => visibility switch
    {
        StationVisibility.Private => "Private",
        StationVisibility.Household => "Household",
        StationVisibility.Server => "Server",
        _ => "",
    };

    /// <summary>Music has no rating scale, and an unrated station has none.</summary>
    public static string Rating(Station station) => string.IsNullOrEmpty(station.Rating) ? "None" : station.Rating;

    public static string Order(StationOrder? order) => order == StationOrder.Random ? "Shuffled" : "In order";
}
