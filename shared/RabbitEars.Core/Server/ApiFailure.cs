using System.Net.Http.Headers;
using System.Text.Json;

namespace RabbitEars.Core.Server;

/// <summary>
/// An error answer. Code is the server's Error.code when the body is the server's own error, and
/// null for anything else answering in its place, as a proxy's page.
/// </summary>
public sealed class ApiFailure(int status, string? code, string message, DateTimeOffset? resumesAt = null, TimeSpan? retryAfter = null, IReadOnlyList<FieldFailure>? fields = null)
    : Exception(message)
{
    public int Status { get; } = status;

    public string? Code { get; } = code;

    /// <summary>With off_air, when the station's next program starts.</summary>
    public DateTimeOffset? ResumesAt { get; } = resumesAt;

    /// <summary>With 429, how long the server asks to be left alone.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;

    /// <summary>With a 400, what is wrong with each field the request named, as "groups.0.conditions.2.text".</summary>
    public IReadOnlyList<FieldFailure> Fields { get; } = fields ?? [];

    /// <summary>The server refused this build as older than it supports.</summary>
    public bool ClientTooOld => Status == 426;

    /// <summary>The server's own unauthorized: the device's token is no longer good. A proxy's 401 has no code.</summary>
    public bool SignedOut => Status == 401 && Code == "unauthorized";

    public bool DeviceLocked => Code == "device_locked";

    public bool NotFound => Status == 404;

    internal static ApiFailure From(int status, byte[] body, RetryConditionHeaderValue? retryAfter)
    {
        var wait = retryAfter?.Delta ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String
                && root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
            {
                DateTimeOffset? resumes = root.TryGetProperty("resumesAt", out var r) && r.TryGetDateTimeOffset(out var at) ? at : null;
                return new ApiFailure(status, code.GetString(), message.GetString()!, resumes, wait, ReadFields(root));
            }
        }
        catch (JsonException)
        {
            // Not the server's own error: a proxy's page or nothing at all.
        }
        return new ApiFailure(status, null, $"The server answered {status}.", null, wait);
    }

    private static List<FieldFailure> ReadFields(JsonElement root)
    {
        var fields = new List<FieldFailure>();
        if (root.TryGetProperty("fields", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var f in list.EnumerateArray())
                if (f.ValueKind == JsonValueKind.Object
                    && f.TryGetProperty("field", out var field) && field.ValueKind == JsonValueKind.String
                    && f.TryGetProperty("message", out var text) && text.ValueKind == JsonValueKind.String)
                    fields.Add(new FieldFailure(field.GetString()!, text.GetString()!));
        return fields;
    }
}

/// <summary>One field a refused request got wrong, and why.</summary>
public sealed record FieldFailure(string Field, string Message);
