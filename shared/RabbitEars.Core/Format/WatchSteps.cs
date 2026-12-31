namespace RabbitEars.Core.Format;

/// <summary>
/// How much of a title or container is watched, in percent: 0 unwatched, 100 watched, and 5 to 95
/// in steps of 5 for anything started and unfinished. The API sends a step where it can
/// (YouTubeVideo.WatchStep, watch states, show progress); a client that counts from its own data
/// computes it here.
/// </summary>
public static class WatchSteps
{
    public const int Unwatched = 0;
    public const int Watched = 100;

    /// <summary>
    /// A movie's, episode's or video's step: 100 once watched (a rewatch included), 0 with no
    /// resume position, else the position's share of the length rounded up to a step in 5..95,
    /// and 5 when the length is unknown or zero.
    /// </summary>
    public static int Title(bool watched, long positionMs, long? durationMs)
    {
        if (watched) return Watched;
        if (positionMs <= 0) return Unwatched;
        return durationMs is > 0 ? Started(positionMs, durationMs.Value) : 5;
    }

    /// <summary>
    /// A container's (show, season, collection, channel, playlist) step over the <paramref name="total"/>
    /// titles the profile may see: 100 when there are none or all are watched, 0 when none is watched
    /// or <paramref name="started"/>, else the watched share in 5..95.
    /// </summary>
    public static int Container(int total, int watched, bool started)
    {
        if (total <= 0 || watched >= total) return Watched;
        if (watched <= 0 && !started) return Unwatched;
        return Started(Math.Max(watched, 0), total);
    }

    public static bool IsWatched(int step) => step >= Watched;

    /// <summary>Started and not finished.</summary>
    public static bool IsPartial(int step) => step is > Unwatched and < Watched;

    /// <summary>A step off the grid of fives taken up to the next one, held in 0..100: what picks the mark's wedge.</summary>
    public static int Snap(int step) => Math.Clamp((int)Math.Ceiling(step / 5.0) * 5, Unwatched, Watched);

    /// <summary>What assistive tech reads for the mark: "Unwatched", "Watched", "45% watched".</summary>
    public static string Label(int step) =>
        step <= Unwatched ? "Unwatched" : IsWatched(step) ? "Watched" : $"{step}% watched";

    /// <summary>The toggle's label: "Mark as Watched" from any unfinished step, "Mark as Unwatched" from watched.</summary>
    public static string ButtonLabel(int step) => IsWatched(step) ? "Mark as Unwatched" : "Mark as Watched";

    /// <summary>What the toggle sets: watched from any unfinished step, unwatched from watched.</summary>
    public static bool Toggled(int step) => !IsWatched(step);

    private static int Started(long part, long whole) => (int)Math.Clamp((part * 20 + whole - 1) / whole, 1, 19) * 5;
}
