using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RabbitEars.Api.Models;
using RabbitEars.Core.Live;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests;

/// <summary>A request as the server received it.</summary>
public sealed record Sent(string Method, string Path, string Query, string? Body, HttpRequestMessage Request)
{
    public JsonElement Json => JsonDocument.Parse(Body ?? "null").RootElement;
}

/// <summary>
/// A server in memory, under the real client stack: what the app sends goes through the generated
/// client and the connection's handlers, and what this answers is read as the network's would be.
/// Paths are under /api/v2; `{id}` in a route stands for any id. An unrouted request answers the
/// server's 404, and a poll of /events is held, as one with nothing to tell, unless routed.
/// </summary>
public sealed partial class FakeServer : HttpMessageHandler
{
    private readonly List<(string Method, Regex Path, Func<Sent, Task<HttpResponseMessage>> Answer)> routes = [];

    public List<Sent> Requests { get; } = [];

    public static readonly ServerEndpoint Endpoint = new(new Uri("https://media.example.com"));

    public static readonly ClientInfo Client = new(ClientName.Windows, "0.1.0", "Test Device");

    public FakeServer On(string method, string path, Func<Sent, HttpResponseMessage> answer) =>
        OnAsync(method, path, s => Task.FromResult(answer(s)));

    public FakeServer OnAsync(string method, string path, Func<Sent, Task<HttpResponseMessage>> answer)
    {
        var pattern = "^" + Regex.Escape(path).Replace(@"\{id}", "[0-9a-f-]{36}") + "$";
        // Later routes win, so a test can override what a recorded set answers.
        routes.Insert(0, (method, new Regex(pattern), answer));
        return this;
    }

    public FakeServer Json(string method, string path, string json, int status = 200) =>
        On(method, path, _ => Answer(status, json));

    public FakeServer Json(string method, string path, object value, int status = 200) =>
        Json(method, path, JsonSerializer.Serialize(value, value.GetType()), status);

    public static HttpResponseMessage Answer(int status, string? json = null) => new((HttpStatusCode)status)
    {
        Content = json is null ? new ByteArrayContent([]) : new StringContent(json, Encoding.UTF8, "application/json"),
    };

    public static HttpResponseMessage Refusal(int status, string code, string message = "Refused.") =>
        Answer(status, JsonSerializer.Serialize(new Dictionary<string, string> { ["code"] = code, ["message"] = message }));

    /// <summary>The requests whose path, under /api/v2, matches; `{id}` for any id.</summary>
    public IReadOnlyList<Sent> Sent(string method, string path)
    {
        var pattern = new Regex("^" + Regex.Escape(path).Replace(@"\{id}", "[0-9a-f-]{36}") + "$");
        return Requests.Where(r => r.Method == method && pattern.IsMatch(r.Path)).ToList();
    }

    public ServerConnection Connect(string? token = "device-token", ServerEndpoint? endpoint = null) => new(endpoint ?? Endpoint, Client, token, this);

    /// <summary>A signed-in context over this server, with me as its Me.</summary>
    public SignedIn SignIn(Me me, IEnumerable<string>? features = null, TimeProvider? time = null, ServerEndpoint? endpoint = null, IAppStore? store = null)
    {
        var connection = Connect(endpoint: endpoint);
        return new SignedIn
        {
            Server = connection,
            Features = new ServerFeatures(features),
            Me = me,
            Live = new LiveEvents(connection.Api, time),
            Navigator = new Navigator(),
            Store = store ?? new MemoryStore(),
            Time = time ?? TimeProvider.System,
        };
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var uri = request.RequestUri!;
        var path = uri.AbsolutePath.StartsWith("/api/v2", StringComparison.Ordinal) ? uri.AbsolutePath[7..] : uri.AbsolutePath;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancel);
        var sent = new Sent(request.Method.Method, path, uri.Query, body, request);
        lock (Requests) Requests.Add(sent);
        var response = await Route(sent, path, cancel);
        // As a real handler does; handlers such as Kiota's retry read the request from it.
        response.RequestMessage = request;
        return response;
    }

    private async Task<HttpResponseMessage> Route(Sent sent, string path, CancellationToken cancel)
    {
        foreach (var (method, pattern, answer) in routes)
            if (method == sent.Method && pattern.IsMatch(path)) return await answer(sent);
        if (path == "/events")
        {
            await Task.Delay(Timeout.Infinite, cancel);
        }
        return Refusal(404, "not_found", $"No route for {sent.Method} {path}.");
    }
}
