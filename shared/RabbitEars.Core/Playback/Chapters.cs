using RabbitEars.Api.Models;

namespace RabbitEars.Core.Playback;

/// <summary>A chapter as the seek bar and the chapter list show it: "3 · Lighthouse Keeper", "Chapter 3".</summary>
public sealed record ChapterRow(string Key, string Label, long StartMs, double Start)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Label;
}

/// <summary>
/// A file's chapters by the rules every Rabbit Ears client shares: in start order, and none for a
/// title with fewer than two, so it shows no chapter interface.
/// </summary>
internal sealed class Chapters
{
    public static readonly Chapters None = new([]);

    public Chapters(IEnumerable<Chapter> chapters)
    {
        var sorted = chapters.OrderBy(c => c.StartMs ?? 0).ThenBy(c => c.Position ?? 0).ToList();
        Rows = sorted.Count < 2 ? [] : [.. sorted.Select((c, i) => new ChapterRow(c.Id?.ToString() ?? i.ToString(System.Globalization.CultureInfo.InvariantCulture), Label(c, i), c.StartMs ?? 0, (c.StartMs ?? 0) / 1000.0))];
    }

    public IReadOnlyList<ChapterRow> Rows { get; }

    /// <summary>The last chapter to start at or before ms; null before the first starts.</summary>
    public int? IndexAt(long ms)
    {
        for (var i = Rows.Count - 1; i >= 0; i--)
            if (Rows[i].StartMs <= ms) return i;
        return null;
    }

    /// <summary>The start of the first chapter to start after ms; null on the last.</summary>
    public long? Next(long ms) => Rows.FirstOrDefault(r => r.StartMs > ms)?.StartMs;

    /// <summary>
    /// More than 3 s into a chapter restarts it; otherwise the chapter before. Null in the first 3 s
    /// of the first chapter and before it.
    /// </summary>
    public long? Previous(long ms)
    {
        if (IndexAt(ms) is not { } current) return null;
        if (ms - Rows[current].StartMs > 3000) return Rows[current].StartMs;
        return current == 0 ? null : Rows[current - 1].StartMs;
    }

    /// <summary>Where a chapter step from ms goes, as Shift with an arrow does: null where it has nowhere to go, and 30 s either way without chapters.</summary>
    public long? Step(long ms, bool forward) =>
        Rows.Count == 0 ? Math.Max(0, ms + (forward ? 30_000 : -30_000)) : forward ? Next(ms) : Previous(ms);

    /// <summary>The chapter at ms, or "Chapters" before the first starts; null without chapters.</summary>
    public string? Line(long ms) => Rows.Count == 0 ? null : IndexAt(ms) is { } i ? Rows[i].Label : "Chapters";

    private static string Label(Chapter chapter, int index) =>
        chapter.Title?.Trim() is { Length: > 0 } title ? $"{index + 1} · {title}" : $"Chapter {index + 1}";
}
