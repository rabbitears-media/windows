using RabbitEars.Api.Models;

namespace RabbitEars.Core.Music;

public enum RepeatMode { Off, All, One }

public static class RepeatModes
{
    /// <summary>What one press of Repeat moves to.</summary>
    public static RepeatMode Cycled(this RepeatMode mode) => mode switch
    {
        RepeatMode.Off => RepeatMode.All,
        RepeatMode.All => RepeatMode.One,
        _ => RepeatMode.Off,
    };

    public static string Label(this RepeatMode mode) => mode == RepeatMode.One ? "Repeat one" : "Repeat";
}

/// <summary>One song in the queue. Id is unique within the queue, since a song may be queued twice.</summary>
public sealed record QueueEntry(int Id, MusicSong Song)
{
    /// <summary>Place in the unshuffled order.</summary>
    internal int Order { get; init; }
}

/// <summary>
/// The music queue: what has played, what plays now and Up next. It lives in the client; the
/// server sees one playback session per song.
/// </summary>
public sealed class AudioQueue
{
    /// <summary>The order a shuffle puts entries in; random but in tests.</summary>
    public delegate IEnumerable<QueueEntry> Shuffler(IReadOnlyList<QueueEntry> entries);

    public static readonly Shuffler RandomOrder = entries =>
    {
        var copy = entries.ToArray();
        System.Random.Shared.Shuffle(copy);
        return copy;
    };

    private List<QueueEntry> entries = [];

    /// <summary>Rises with every shuffle on or off, so a song's start can tell one was made meanwhile.</summary>
    private int shuffles;

    public AudioQueue()
    {
    }

    /// <summary>Starts at <paramref name="start"/>; shuffled, every song in the shuffle's order, its first playing.</summary>
    public AudioQueue(IReadOnlyList<MusicSong> songs, int start, string source, Guid? playlistId = null, bool shuffled = false, Shuffler? order = null)
    {
        entries = [.. songs.Select((song, i) => new QueueEntry(i, song) { Order = i })];
        Index = start >= 0 && start < songs.Count ? start : 0;
        Source = source;
        PlaylistId = playlistId;
        if (!shuffled) return;
        entries = [.. (order ?? RandomOrder)(entries)];
        Index = 0;
        Shuffled = true;
        shuffles++;
    }

    public IReadOnlyList<QueueEntry> Entries => entries;

    public int Index { get; private set; }

    public bool Shuffled { get; private set; }

    public RepeatMode Repeat { get; set; }

    /// <summary>What it plays from, as in "Playing from In Rainbows".</summary>
    public string Source { get; private set; } = "";

    /// <summary>The music playlist it plays from, sent with each song's playback.</summary>
    public Guid? PlaylistId { get; private set; }

    public QueueEntry? Current => Index < entries.Count ? entries[Index] : null;

    public IReadOnlyList<QueueEntry> UpNext => entries.Count == 0 ? [] : entries[(Index + 1)..];

    public AudioQueue Clone() => new()
    {
        entries = [.. entries],
        Index = Index,
        Shuffled = Shuffled,
        Repeat = Repeat,
        Source = Source,
        PlaylistId = PlaylistId,
        shuffles = shuffles,
    };

    /// <summary>
    /// Shuffling keeps the current song and puts every other one in Up next, in the shuffle's
    /// order; turning it off puts every song back in its unshuffled place around the current one.
    /// </summary>
    public void SetShuffle(bool on, Shuffler order)
    {
        Shuffled = on;
        shuffles++;
        if (Current is not { } current) return;
        entries = on
            ? [current, .. order([.. entries.Where(e => e.Id != current.Id)])]
            : [.. entries.OrderBy(e => e.Order)];
        Index = entries.FindIndex(e => e.Id == current.Id);
    }

    /// <summary>Moves an Up next entry from one place in Up next to another, as a list's drag does.</summary>
    public void MoveUpNext(int from, int to)
    {
        var count = UpNext.Count;
        if (from < 0 || from >= count || to < 0 || to >= count) return;
        var entry = entries[Index + 1 + from];
        entries.RemoveAt(Index + 1 + from);
        entries.Insert(Index + 1 + to, entry);
        if (!Shuffled) entries = [.. entries.Select((e, i) => e with { Order = i })];
    }

    /// <summary>Removes an Up next entry; what has played and the song playing stay.</summary>
    public void Remove(int id)
    {
        var at = entries.FindIndex(e => e.Id == id);
        if (at > Index) entries.RemoveAt(at);
    }

    public void ClearUpNext()
    {
        if (entries.Count > 0) entries.RemoveRange(Index + 1, entries.Count - Index - 1);
    }

    /// <summary>Moves on; false at the end of a queue that does not repeat. Repeat one holds the song only when it ends on its own.</summary>
    public bool Next(bool auto)
    {
        if (Current is null) return false;
        if (auto && Repeat == RepeatMode.One) return true;
        if (Index + 1 < entries.Count)
        {
            Index++;
            return true;
        }
        if (Repeat == RepeatMode.Off) return false;
        Index = 0;
        return true;
    }

    /// <summary>Steps back, wrapping to the end only when the queue repeats.</summary>
    public void Previous()
    {
        if (Index > 0) Index--;
        else if (Repeat != RepeatMode.Off) Index = Math.Max(0, entries.Count - 1);
    }

    /// <summary>Plays an entry now; the ones before it are skipped into history.</summary>
    public bool Jump(int id)
    {
        var at = entries.FindIndex(e => e.Id == id);
        if (at < 0) return false;
        Index = at;
        return true;
    }

    /// <summary>
    /// Moves to the song that has started from <paramref name="candidate"/>, a copy of this queue; a
    /// shuffle on or off made while it started is made again around it, so the queue ends as if it
    /// had been playing.
    /// </summary>
    internal bool Settle(int id, AudioQueue candidate, Shuffler order)
    {
        if (!Jump(id)) return false;
        if (shuffles != candidate.shuffles) SetShuffle(Shuffled, order);
        return true;
    }
}
