using System.Runtime.InteropServices;
using RabbitEars.Api;
using RabbitEars.Api.Models;

namespace RabbitEars.Core.Session;

/// <summary>
/// Errors worth an admin's attention, sent as they are to the server's Logs through
/// reportClientErrors, which scrubs and cuts them: a field that could not be read, a failure
/// nothing expected. Each context and message goes once, at most 50 in any hour, in batches of at
/// most 25. They wait in memory, at most 25, until a profile is browsing; a batch the server does
/// not take is dropped.
/// </summary>
public sealed class ErrorReporter(string appVersion = "unknown", TimeProvider? time = null)
{
    internal const int HourlyLimit = 50;

    /// <summary>reportClientErrors' entries maxItems.</summary>
    internal const int BatchLimit = 25;

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly HashSet<string> seen = [];
    private readonly List<DateTimeOffset> recent = [];
    private readonly List<ClientError> held = [];
    private RabbitEarsApiClient? api;

    /// <param name="context">Where: the screen or operation, as `home` or `getMe`.</param>
    /// <param name="message">What went wrong, in the words of the error or the screen.</param>
    public void Report(string context, string message, string? detail = null)
    {
        var at = time.GetUtcNow();
        lock (held)
        {
            recent.RemoveAll(t => at - t >= TimeSpan.FromHours(1));
            if (recent.Count >= HourlyLimit || held.Count >= BatchLimit || !seen.Add(context + "\n" + message)) return;
            recent.Add(at);
            held.Add(new ClientError
            {
                Id = Guid.CreateVersion7(),
                At = at,
                Message = string.IsNullOrWhiteSpace(message) ? "Unknown error." : message,
                Context = context.Length == 0 ? "app" : context,
                Detail = string.IsNullOrEmpty(detail) ? null : detail,
            });
        }
        Send();
    }

    /// <summary>An exception nothing expected, with its type and stack as the detail.</summary>
    public void Report(string context, Exception error) => Report(context, error.Message, error.ToString());

    /// <summary>Sends what waits, and from now on each report as it comes, through the signed-in api.</summary>
    internal void Connect(RabbitEarsApiClient signedIn)
    {
        api = signedIn;
        Send();
    }

    internal void Disconnect() => api = null;

    private void Send()
    {
        if (api is not { } to) return;
        List<ClientError> batch;
        lock (held)
        {
            if (held.Count == 0) return;
            batch = [.. held];
            held.Clear();
        }
        _ = SendAsync(to, batch);
    }

    private async Task SendAsync(RabbitEarsApiClient to, List<ClientError> batch)
    {
        try
        {
            await to.ClientErrors.PostAsync(new ClientErrorBatch
            {
                AppVersion = appVersion,
                OsVersion = RuntimeInformation.OSDescription,
                Entries = batch,
            });
        }
        catch (Exception)
        {
            // Dropped: a report is never worth a retry loop of its own.
        }
    }
}
