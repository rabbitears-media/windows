namespace RabbitEars.Core.YouTube;

/// <summary>Reads a list again at most once a minute, however many watch changes call for it.</summary>
internal sealed class Pace(TimeProvider time, Action reload)
{
    internal static readonly TimeSpan Period = TimeSpan.FromSeconds(60);

    private DateTimeOffset readAt;
    private int waiting;

    /// <summary>The list was read now.</summary>
    public void Read() => readAt = time.GetUtcNow();

    /// <summary>Reloads once the pace since the last read allows; a call meanwhile rides on the wait.</summary>
    public async Task CallAsync()
    {
        if (Interlocked.Exchange(ref waiting, 1) == 1) return;
        var wait = readAt + Period - time.GetUtcNow();
        if (wait > TimeSpan.Zero) await Task.Delay(wait, time);
        Volatile.Write(ref waiting, 0);
        reload();
    }
}
