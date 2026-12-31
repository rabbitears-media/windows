using RabbitEars.Api;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Playback;

/// <summary>The session ended without this player: its message tells the viewer why.</summary>
internal sealed class SessionEnded(string notice) : Exception(notice);

/// <summary>
/// One playback session against the server: starts it, reports position and throughput, changes
/// tracks and quality, walks the plan on failure and ends it. A session the server ended starts
/// again where it stood, unless another device took it with Move here or the server's admin
/// stopped it.
/// </summary>
internal sealed class PlaybackSession(RabbitEarsApiClient api, Func<long?, CancellationToken, Task<PlaybackStream>> begin)
{
    // Set by starting again after the server ended the session; a report the new one takes clears it.
    private bool again;
    private bool closed;
    private Task? starting;
    private Task? ending;

    public PlaybackStream? Stream { get; private set; }

    /// <summary>The session is ending, or has ended, by this player.</summary>
    public bool Ending => ending is not null;

    private Guid Id => Stream?.SessionId ?? throw new InvalidOperationException("No session has started.");

    private static long At(long ms) => Math.Max(0, ms);

    public Task<PlaybackStream> StartAsync(long? positionMs, CancellationToken cancel)
    {
        var start = Create(positionMs, cancel);
        starting = start;
        return start;
    }

    private async Task<PlaybackStream> Create(long? positionMs, CancellationToken cancel) =>
        Stream = await begin(positionMs is { } ms ? At(ms) : null, cancel);

    /// <summary>Reports the position; false once the server has ended the session.</summary>
    public async Task<bool> PositionAsync(long ms, bool paused)
    {
        try
        {
            await api.Playback.Sessions[Id].Position.PutAsync(new PositionReport { PositionMs = At(ms), Paused = paused });
            again = false;
            return true;
        }
        catch (ApiFailure f) when (f.NotFound)
        {
            return false;
        }
    }

    /// <summary>
    /// Reports ms before playing on after a pause the session may not have outlived, or before a
    /// change: one the server ended starts again there. A report that cannot reach the server goes on.
    /// </summary>
    public async Task<PlaybackUpdate?> ResumeAsync(long ms, bool paused)
    {
        bool open;
        try
        {
            open = await PositionAsync(ms, paused);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
        return open || again ? null : await RestartAsync(ms);
    }

    public async Task<PlaybackUpdate> ThroughputAsync(ThroughputTelemetry telemetry) =>
        Take(await api.Playback.Sessions[Id].Throughput.PutAsync(telemetry));

    public Task StallAsync(long ms) =>
        api.Playback.Sessions[Id].Events.PostAsync(new PlaybackEvent { Kind = PlaybackEventKind.Stall, PositionMs = At(ms) });

    /// <summary>The viewer's pick, which replaces the session's whole selection.</summary>
    public async Task<PlaybackUpdate?> TracksAsync(TrackSelection selection, long ms, bool paused) =>
        await ResumeAsync(ms, paused) ?? Take(await api.Playback.Sessions[Id].Tracks.PutAsync(selection));

    /// <summary>The viewer picked a quality: the network group saying so.</summary>
    public async Task<PlaybackUpdate?> NetworkAsync(NetworkPathCapabilities network, long ms, bool paused) =>
        await ResumeAsync(ms, paused) ?? Take(await api.Playback.Sessions[Id].Network.PutAsync(network));

    /// <summary>
    /// The player could not play the entry in use, which the server marks bad: the answer is the
    /// next entry's stream, or null when the plan has none left.
    /// </summary>
    public async Task<PlaybackUpdate?> FailedAsync(long ms, string reason)
    {
        try
        {
            return Take(await api.Playback.Sessions[Id].Events.PostAsync(new PlaybackEvent
            {
                Kind = PlaybackEventKind.Client_failure,
                PositionMs = At(ms),
                Reason = reason.Length > 500 ? reason[..500] : reason,
            }));
        }
        catch (ApiFailure f) when (f.Status == 409)
        {
            return null;
        }
        catch (ApiFailure f) when (f.NotFound && !again)
        {
            return await RestartAsync(ms);
        }
    }

    /// <summary>
    /// What the viewer is told of the session's end: where another device took it with Move here,
    /// or that the server's admin stopped it; null for any other end, or when the server can't say.
    /// </summary>
    public async Task<string?> NoticeAsync()
    {
        try
        {
            var session = await api.Playback.Sessions[Id].GetAsync();
            if (session?.MovedToDeviceName is { Length: > 0 } device) return $"Moved to {device}";
            if (session?.EndReason == SessionEndReason.Admin)
                return session.EndMessage is { Length: > 0 } message ? $"Stopped by the server’s admin: {message}" : "Stopped by the server’s admin.";
            return null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<PlaybackUpdate?> RestartAsync(long ms)
    {
        if (await NoticeAsync() is { } notice) throw new SessionEnded(notice);
        if (closed) return null;
        again = true;
        var stream = await StartAsync(ms, CancellationToken.None);
        // Ended while the server was starting it again: that end ends the new session.
        return closed ? null : new PlaybackUpdate { Action = PlaybackUpdate_action.Restart, Stream = stream };
    }

    private PlaybackUpdate Take(PlaybackUpdate? update)
    {
        if (update?.Stream is null) throw new InvalidOperationException("The server answered no stream.");
        Stream = update.Stream;
        return update;
    }

    /// <summary>
    /// Ends the session once a start in flight has answered, recording ms as its final position
    /// when given. Nothing starts again after; a later call waits for the first's end.
    /// </summary>
    public Task EndAsync(long? ms) => ending ??= Finish(ms);

    private async Task Finish(long? ms)
    {
        closed = true;
        try
        {
            if (starting is not null) await starting;
        }
        catch (Exception)
        {
            // A start that failed left no session to end.
        }
        if (Stream?.SessionId is not { } id) return;
        await api.Playback.Sessions[id].DeleteAsync(q => q.QueryParameters.PositionMs = ms is { } at ? At(at) : null);
    }
}
