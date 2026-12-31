using System.Globalization;
using RabbitEars.Api.Models;

namespace RabbitEars.Core.Format;

/// <summary>What a tile, row or heading says of an item, and the line under it.</summary>
public static class Titles
{
    /// <summary>The title shown: metadata.title, else the one parsed from the file name; "" for neither.</summary>
    public static string Title(Item item) => item.Metadata?.Title ?? item.ParsedTitle ?? "";

    /// <summary>The year shown: the parsed one, else the release date's.</summary>
    public static int? Year(Item item) => item.ParsedYear ?? item.Metadata?.ReleaseDate?.Year;

    /// <summary>"Dune (2021)"; the title alone for no year.</summary>
    public static string WithYear(string title, int? year) => year is { } y ? $"{title} ({y.ToString(CultureInfo.InvariantCulture)})" : title;

    /// <summary>"Season 2"; a season without a positive number (Specials) keeps its own name.</summary>
    public static string SeasonTitle(Item season) =>
        season.SeasonNumber is > 0 and var n ? $"Season {n.ToString(CultureInfo.InvariantCulture)}" : Title(season);

    /// <summary>"S1 E5", a missing number reading 0.</summary>
    public static string EpisodeCode(Item episode) => $"S{episode.SeasonNumber ?? 0} E{episode.EpisodeNumber ?? 0}";

    /// <summary>The episode's title, or null when it is only the code the server gives an untitled episode ("S01E05").</summary>
    public static string? EpisodeTitle(Item episode)
    {
        var title = Title(episode);
        var code = new string(title.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        var e = code.IndexOf('E', StringComparison.Ordinal);
        if (code.Length > 0 && code[0] == 'S' && e > 1 && Same(code[1..e], episode.SeasonNumber) && Same(code[(e + 1)..], episode.EpisodeNumber))
            return null;
        return title;
    }

    private static bool Same(string digits, int? number) =>
        digits.Length > 0 && digits.All(char.IsAsciiDigit) && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n == (number ?? 0);

    /// <summary>The content rating ("PG-13") of a movie, or of the show a season or episode belongs to (pass that show); null for none.</summary>
    public static string? ContentRating(Item? movieOrShow) =>
        movieOrShow?.Metadata?.ContentRating is { Length: > 0 } rating ? rating : null;

    /// <summary>A movie's line: "1h 54m · 2024".</summary>
    public static string MovieLine(Item movie) =>
        Words.Join(TimeText.Runtime(movie.Metadata?.RuntimeMinutes), Year(movie)?.ToString(CultureInfo.InvariantCulture));

    /// <summary>A show's line: "49m · 3 seasons"; no seasons count for zero.</summary>
    public static string ShowLine(Item show, int seasons) =>
        Words.Join(TimeText.Runtime(show.Metadata?.RuntimeMinutes), seasons > 0 ? Words.Count(seasons, "season") : null);

    /// <summary>
    /// A season's line: "49m · 8 episodes · 2022". The runtime is the season's own, else
    /// <paramref name="typicalMinutes"/> (its show's), else its first episode's; the year is the
    /// season's, else its first episode's, else the server's firstEpisodeYear.
    /// </summary>
    public static string SeasonLine(Item season, int episodes, int? typicalMinutes = null, Item? firstEpisode = null) =>
        Words.Join(
            TimeText.Runtime(season.Metadata?.RuntimeMinutes ?? typicalMinutes ?? firstEpisode?.Metadata?.RuntimeMinutes),
            episodes > 0 ? Words.Count(episodes, "episode") : null,
            (Year(season) ?? (firstEpisode is null ? null : Year(firstEpisode)) ?? season.FirstEpisodeYear)?.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// An episode's line: on its own show's or season's page ("28m · Oct 31, 1999") its air date,
    /// anywhere else ("28m · Silicon Valley") its show's title, then <paramref name="left"/> (a
    /// <see cref="TimeText.Left"/>) while in progress.
    /// </summary>
    public static string EpisodeLine(Item episode, bool inContext, string? left = null) =>
        Words.Join(
            TimeText.Runtime(episode.Metadata?.RuntimeMinutes),
            inContext ? TimeText.AirDate(episode.Metadata?.ReleaseDate) : episode.ShowTitle,
            left);

    /// <summary>A video's line: "18m 5s · yesterday · ThePrimeagen"; on its channel's own page the channel is left out.</summary>
    public static string VideoLine(YouTubeVideo video, bool inChannel, DateOnly today) =>
        Words.Join(TimeText.Duration(video.DurationMs), TimeText.Since(video.PublishedOn, today), inChannel ? null : video.ChannelTitle);
}
