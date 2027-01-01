using RabbitEars.Core.Format;

namespace RabbitEars.Core.Playback;

public enum ScrubDirection { Back, Forward }

/// <summary>A held key's scan: Number 1 to 4, the seconds each tick moves, and its speed as a badge reads it.</summary>
public sealed record ScrubStage(int Number, int MoveSeconds, string Speed);

/// <summary>
/// How a TV remote or a controller moves a scrub target, as every TV client does. A press moves one
/// step of the profile's skip seconds, or a step more than the last when it comes the same way
/// within <see cref="QuickGapMs"/>, up to <see cref="MaxSteps"/>. A press held past
/// <see cref="HoldDelayMs"/> scans each <see cref="ScanIntervalMs"/> by a fixed ramp that ignores the
/// step. A media press (Rewind, Fast forward, the triggers) moves at least <see cref="MediaSteps"/>
/// steps and scans from stage 2. Times are milliseconds on one clock; positions are milliseconds.
/// </summary>
public sealed class RemoteScrub(int backSeconds = 10, int forwardSeconds = 10)
{
    public const long HoldDelayMs = 500;
    public const long ScanIntervalMs = 250;
    public const long QuickGapMs = 600;
    public const int MaxSteps = 6;
    public const int MediaSteps = 3;

    // Each from the milliseconds held it starts at.
    private static readonly (long From, ScrubStage Stage)[] Stages =
    [
        (500, new(1, 10, "40 s a second")),
        (2_000, new(2, 30, "2 min a second")),
        (4_000, new(3, 60, "4 min a second")),
        (8_000, new(4, 150, "10 min a second")),
    ];

    private Hold? hold;
    private (ScrubDirection Direction, long Time, int Steps)? last;
    private long origin;
    private long duration;

    /// <summary>The pending position; null while not scrubbing.</summary>
    public long? Target { get; private set; }

    /// <summary>Where the scrub began, which cancelling goes back to.</summary>
    public long Origin => origin;

    /// <summary>Playback was running as the scrub began; cancelling leaves it so.</summary>
    public bool PlayingBefore { get; private set; } = true;

    /// <summary>A press at <paramref name="at"/>; the first while idle starts a scrub from position. The new target.</summary>
    public long Press(ScrubDirection direction, long at, long position, long duration, bool media = false, bool playing = true)
    {
        if (Target is null)
        {
            origin = position;
            this.duration = duration;
            PlayingBefore = playing;
        }
        var quick = last is { } prior && prior.Direction == direction && at - prior.Time <= QuickGapMs;
        var steps = Math.Min(MaxSteps, Math.Max(media ? MediaSteps : 1, quick ? last!.Value.Steps + 1 : 1));
        last = (direction, at, steps);
        hold = new Hold(direction, at, media);
        return MoveTo(Signed(steps * Seconds(direction), direction));
    }

    public void Release()
    {
        if (hold is not null) hold.Released = true;
    }

    /// <summary>The target after this tick's scan move; null before the scan starts, or once released or halted at either end.</summary>
    public long? Scan(long at)
    {
        if (hold is not { } held || Scanning(at) is not { } stage) return null;
        var next = MoveTo(Signed(stage.MoveSeconds, held.Direction));
        if (next <= 0 || next >= duration) held.Halted = true;
        return next;
    }

    public ScrubStage? Scanning(long at) =>
        hold is { Released: false, Halted: false } held ? Stage(at - held.Began, held.Media ? 2 : 1) : null;

    /// <summary>Seconds the next quick press would move, once presses are growing.</summary>
    public int? NextStep(long at)
    {
        if (Target is null || last is not { Steps: > 1 } click || at - click.Time > QuickGapMs || Scanning(at) is not null) return null;
        return Signed(Math.Min(MaxSteps, click.Steps + 1) * Seconds(click.Direction), click.Direction);
    }

    /// <summary>What Scanning and NextStep answer can still change as time passes: a key held may scan, and the next-step hint lapses.</summary>
    public bool Changing(long at) => hold is { Released: false, Halted: false } || NextStep(at) is not null;

    /// <summary>Commits: the position to seek to, or null while not scrubbing.</summary>
    public long? Confirm()
    {
        var target = Target;
        End();
        return target;
    }

    /// <summary>Cancels: the position the scrub began at, or null while not scrubbing.</summary>
    public long? Cancel()
    {
        var back = Target is null ? (long?)null : origin;
        End();
        return back;
    }

    /// <summary>The scan stage for a key held heldMs, at least least; null before it scans.</summary>
    public static ScrubStage? Stage(long heldMs, int least = 1)
    {
        var reached = Stages.LastOrDefault(s => s.From <= heldMs).Stage;
        if (reached is null) return null;
        return reached.Number >= least ? reached : Stages[least - 1].Stage;
    }

    /// <summary>"40 s", "1 min", "2 min 30 s".</summary>
    public static string Amount(int seconds)
    {
        var whole = Math.Abs(seconds);
        var (minutes, secs) = (whole / 60, whole % 60);
        return minutes == 0 ? $"{secs} s" : secs == 0 ? $"{minutes} min" : $"{minutes} min {secs} s";
    }

    /// <summary>"+1:00", "-0:30".</summary>
    public static string Total(int seconds) => (seconds < 0 ? "-" : "+") + TimeText.Clock(Math.Abs(seconds));

    private void End()
    {
        Target = null;
        hold = null;
        last = null;
    }

    private long MoveTo(int deltaSeconds)
    {
        var next = Math.Clamp((Target ?? origin) + deltaSeconds * 1000L, 0, Math.Max(0, duration));
        Target = next;
        return next;
    }

    private int Seconds(ScrubDirection direction) => direction == ScrubDirection.Back ? backSeconds : forwardSeconds;

    private static int Signed(int seconds, ScrubDirection direction) => direction == ScrubDirection.Back ? -seconds : seconds;

    private sealed class Hold(ScrubDirection direction, long began, bool media)
    {
        public ScrubDirection Direction => direction;

        public long Began => began;

        public bool Media => media;

        public bool Released { get; set; }

        public bool Halted { get; set; }
    }
}
