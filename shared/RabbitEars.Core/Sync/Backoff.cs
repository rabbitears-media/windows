namespace RabbitEars.Core.Sync;

/// <summary>The wait before a failing request is tried again: a second, doubling to thirty at most, and a second again once one succeeds.</summary>
internal struct Backoff()
{
    internal static readonly TimeSpan First = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    private TimeSpan wait = First;

    public void Succeeded() => wait = First;

    /// <summary>The wait for this failure; the next one waits twice as long.</summary>
    public TimeSpan Failed()
    {
        var now = wait;
        wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, Longest.Ticks));
        return now;
    }
}
