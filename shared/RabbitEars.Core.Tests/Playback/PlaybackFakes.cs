using RabbitEars.Core.Playback;

namespace RabbitEars.Core.Tests.Playback;

/// <summary>A platform player that does what it is told at once and raises its events when the test says.</summary>
internal sealed class FakePlayer : IVideoPlayer
{
    public PlayerState State { get; private set; }

    public long PositionMs { get; set; }

    public long? DurationMs { get; set; }

    public double Volume { get; set; } = 1;

    public bool Muted { get; set; }

    public DecoderSupport Decoders { get; set; } = new(false, false, false, false, false);

    public PlayerTelemetry Measured { get; set; } = new(5_000_000, 20_000, null, null);

    public List<PlayerSource> Opened { get; } = [];

    public List<long> Seeks { get; } = [];

    public List<Uri?> Subtitles { get; } = [];

    public (int Index, int Count)? Audio { get; private set; }

    public bool Closed { get; private set; }

    public event Action<long>? PositionChanged;

    public event Action<PlayerState>? StateChanged;

    public event Action? Ended;

    public event Action<string>? Failed;

    public event Action<Uri>? SubtitlesFailed;

    public event Action<bool>? SkipRequested;

    public event Action? StopRequested;

    public Task<DecoderSupport> ProbeDecodersAsync() => Task.FromResult(Decoders);

    public void Open(PlayerSource source)
    {
        Opened.Add(source);
        Closed = false;
        PositionMs = 0;
        Set(PlayerState.Opening);
    }

    public void Close()
    {
        Closed = true;
        Set(PlayerState.Idle);
    }

    public void Play() => Set(PlayerState.Playing);

    public void Pause()
    {
        if (State != PlayerState.Idle) Set(PlayerState.Paused);
    }

    public void Seek(long ms)
    {
        Seeks.Add(ms);
        PositionMs = ms;
    }

    public void SelectAudio(int index, int count) => Audio = (index, count);

    public void ShowSubtitles(Uri? sidecar) => Subtitles.Add(sidecar);

    public PlayerTelemetry Telemetry() => Measured;

    public void Move(long ms)
    {
        PositionMs = ms;
        PositionChanged?.Invoke(ms);
    }

    public void End() => Ended?.Invoke();

    public void Fail(string reason) => Failed?.Invoke(reason);

    public void SidecarFailed(Uri sidecar) => SubtitlesFailed?.Invoke(sidecar);

    public void ControlsSkip(bool forward) => SkipRequested?.Invoke(forward);

    public void ControlsStop() => StopRequested?.Invoke();

    private void Set(PlayerState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(state);
    }
}

/// <summary>A clock that moves only when the test advances it, firing the timers it passes; its zone is UTC.</summary>
internal sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    private readonly List<Timer> timers = [];
    private DateTimeOffset now = start;

    public override DateTimeOffset GetUtcNow()
    {
        lock (timers) return now;
    }

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public void Advance(TimeSpan by)
    {
        List<Timer> due;
        lock (timers)
        {
            now += by;
            due = [.. timers.Where(t => t.Due <= now).OrderBy(t => t.Due)];
            timers.RemoveAll(due.Contains);
        }
        foreach (var timer in due) timer.Fire();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    private sealed class Timer(ManualTime owner, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner.timers)
            {
                owner.timers.Remove(this);
                if (dueTime == Timeout.InfiniteTimeSpan) return true;
                Due = owner.now + dueTime;
                owner.timers.Add(this);
            }
            return true;
        }

        public void Fire() => callback(state);

        public void Dispose()
        {
            lock (owner.timers) owner.timers.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }
    }
}

internal static class Wait
{
    /// <summary>Waits up to 2 s for work the view model began without the test awaiting it.</summary>
    public static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }

    /// <summary>Moves time on a quarter second at a time, up to two minutes, until condition holds.</summary>
    public static async Task Ticking(ManualTime time, Func<bool> condition)
    {
        for (var i = 0; i < 480 && !condition(); i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(250));
            for (var j = 0; j < 5 && !condition(); j++) await Task.Delay(2, TestContext.Current.CancellationToken);
        }
        Assert.True(condition());
    }
}
