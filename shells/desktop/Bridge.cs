using System.Buffers;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Windows.ApplicationModel;

namespace RabbitEars;

/// <summary>
/// The shell's half of src/shared/platform/host.ts: the page's fetch messages
/// made natively, since the server's API answers no origin but its own.
/// Every request gets exactly one reply, or the page's fetch never settles.
/// </summary>
internal static class Bridge
{
    private static readonly HttpClient Http = new(
        new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            // The page sends its own credentials in its headers; the shell keeps no cookies.
            UseCookies = false,
        }
    )
    {
        // As long as the Apple clients give an API request (apple/api/Sources/RabbitEarsAPI/Connection.swift:118).
        Timeout = TimeSpan.FromSeconds(30),
    };

    // .NET sends no User-Agent of its own, and a proxy or firewall in front of the server may refuse
    // a request without one. A request that names its own keeps it.
    static Bridge()
    {
        var v = Package.Current.Id.Version;
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"RabbitEars/{v.Major}.{v.Minor}.{v.Build}.{v.Revision} (Windows)");
    }

    public sealed record FetchRequest(
        long Id,
        string Method,
        string Url,
        List<(string Name, string Value)> Headers,
        string? Body
    );

    /// <summary>Throws on a message that is not a well-formed fetch.</summary>
    public static FetchRequest ParseFetch(JsonElement message)
    {
        var headers = new List<(string, string)>();
        if (message.TryGetProperty("headers", out var list))
            foreach (var pair in list.EnumerateArray())
                headers.Add((pair[0].GetString()!, pair[1].GetString()!));
        return new FetchRequest(
            message.GetProperty("id").GetInt64(),
            message.GetProperty("method").GetString()!,
            message.GetProperty("url").GetString()!,
            headers,
            message.TryGetProperty("body", out var body) ? body.GetString() : null
        );
    }

    public static async Task<string> FetchAsync(FetchRequest request)
    {
        try
        {
            if (
                !Uri.TryCreate(request.Url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            )
                return Failure(request.Id, $"Only http and https URLs can be fetched: {request.Url}");

            using var message = new HttpRequestMessage(new HttpMethod(request.Method), uri);
            if (request.Body is not null)
                message.Content = new ByteArrayContent(Convert.FromBase64String(request.Body));
            foreach (var (name, value) in request.Headers)
                if (!message.Headers.TryAddWithoutValidation(name, value))
                    message.Content?.Headers.TryAddWithoutValidation(name, value);

            using var response = await Http.SendAsync(message, HttpCompletionOption.ResponseContentRead);
            var body = await response.Content.ReadAsByteArrayAsync();
            return Reply(
                request.Id,
                w =>
                {
                    w.WriteNumber("status", (int)response.StatusCode);
                    w.WriteStartArray("headers");
                    foreach (var header in response.Headers.Concat(response.Content.Headers))
                        foreach (var value in header.Value)
                        {
                            w.WriteStartArray();
                            w.WriteStringValue(header.Key);
                            w.WriteStringValue(value);
                            w.WriteEndArray();
                        }
                    w.WriteEndArray();
                    w.WriteString("body", Convert.ToBase64String(body));
                }
            );
        }
        catch (Exception e)
        {
            return Failure(request.Id, e.Message);
        }
    }

    private static string Failure(long id, string error) => Reply(id, w => w.WriteString("error", error));

    private static string Reply(long id, Action<Utf8JsonWriter> fill)
    {
        var buffer = new ArrayBufferWriter<byte>();
        // Unescaped HTML-sensitive characters, every base64 '+' among them, are safe only while this
        // JSON goes to PostWebMessageAsJson alone, never into HTML.
        var options = new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using (var w = new Utf8JsonWriter(buffer, options))
        {
            w.WriteStartObject();
            w.WriteString("type", "fetch");
            w.WriteNumber("id", id);
            fill(w);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
