using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using RabbitEars.Core.Session;
using RabbitEars.Core.Tests.Sync;

namespace RabbitEars.Core.Tests.Session;

/// <summary>A clock that moves only when told, firing the timers due as it passes them.</summary>
public sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    private readonly List<Timer> timers = [];
    private readonly DateTimeOffset started = start;
    private DateTimeOffset now = start;

    public ManualTime() : this(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero))
    {
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (timers) return now;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Whether a timer is set to fire at the given time from the start, as a wait just begun.</summary>
    public bool HasTimerAt(TimeSpan sinceStart)
    {
        lock (timers) return timers.Any(t => t.Due == started + sinceStart);
    }

    public void Advance(TimeSpan by)
    {
        DateTimeOffset until;
        lock (timers) until = now + by;
        while (true)
        {
            Timer? due;
            lock (timers)
            {
                due = timers.Where(t => t.Due <= until).MinBy(t => t.Due);
                if (due is null)
                {
                    now = until;
                    return;
                }
                now = due.Due!.Value;
                due.Due = due.Period > TimeSpan.Zero ? now + due.Period : null;
                if (due.Due is null) timers.Remove(due);
            }
            due.Fire();
        }
    }

    private sealed class Timer(ManualTime time, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset? Due { get; set; }

        public TimeSpan Period { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (time.timers)
            {
                Period = period == Timeout.InfiniteTimeSpan ? TimeSpan.Zero : period;
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : time.now + dueTime;
                time.timers.Remove(this);
                if (Due is not null) time.timers.Add(this);
            }
            return true;
        }

        public void Fire() => callback(state);

        public void Dispose()
        {
            lock (time.timers) time.timers.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// The network a session reaches: each origin, as `https://media.example.com`, answered by its own
/// fake server, and any other origin failing as a host that does not answer.
/// </summary>
public sealed class Network : HttpMessageHandler
{
    private readonly Dictionary<string, HttpMessageInvoker> servers = [];
    private readonly Dictionary<string, Func<Exception>> failures = [];

    public List<Uri> Asked { get; } = [];

    public Network Serve(string origin, FakeServer server)
    {
        servers[origin] = new HttpMessageInvoker(server, disposeHandler: false);
        return this;
    }

    /// <summary>origin no longer answers, as a server that moved away from it.</summary>
    public Network Drop(string origin)
    {
        servers.Remove(origin);
        return this;
    }

    public Network Fail(string origin, HttpRequestError error)
    {
        failures[origin] = () => new HttpRequestException(error, "Failed.");
        return this;
    }

    /// <summary>Requests to origin are held until cancelled, as by a host that takes the connection and never answers.</summary>
    public Network Hold(string origin)
    {
        held.Add(origin);
        return this;
    }

    private readonly HashSet<string> held = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var uri = request.RequestUri!;
        lock (Asked) Asked.Add(uri);
        var origin = uri.GetLeftPart(UriPartial.Authority);
        if (held.Contains(origin)) await Task.Delay(Timeout.Infinite, cancel);
        if (servers.TryGetValue(origin, out var server)) return await server.SendAsync(request, cancel);
        throw failures.TryGetValue(origin, out var fail) ? fail() : new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused.");
    }

    /// <summary>Whether anything asked at origin carried a token.</summary>
    public bool TokenSentTo(string origin, FakeServer server) =>
        server.Requests.Any(r => r.Request.RequestUri!.GetLeftPart(UriPartial.Authority) == origin && r.Request.Headers.Authorization is not null);
}

public static class Kit
{
    public const string Https = "https://media.example.com";

    public static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static readonly ClientInfo Windows = FakeServer.Client;

    public static readonly ClientInfo Xbox = new(ClientName.Xbox, "0.1.0", "Xbox Series X");

    public static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++) await Task.Delay(10, Cancel);
        Assert.True(condition());
    }

    /// <summary>The set's Me with each change made to its JSON.</summary>
    public static string Me(string set = "current", Action<JsonObject>? change = null)
    {
        var me = JsonNode.Parse(Contract.Read(set, "getMe.json"))!.AsObject();
        change?.Invoke(me);
        return me.ToJsonString();
    }

    public static string SignInResult(string me, string token = "new-token", string? households = null) =>
        $$"""{"token":"{{token}}","me":{{me}}{{(households is null ? "" : $",\"households\":{households}")}}}""";

    public static string Health(string version = "0.65.0", string name = "Media", bool passwordReset = false, string? publicUrl = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["status"] = "ok",
            ["version"] = version,
            ["serverName"] = name,
            ["passwordReset"] = passwordReset,
            ["publicUrl"] = publicUrl,
        });

    /// <summary>The set's server, answering too the lock and unlock every profile pick sends.</summary>
    public static FakeServer Server(string set = "current") =>
        Contract.Server(set)
            .On("POST", "/me/lock", _ => FakeServer.Answer(204))
            .On("POST", "/profiles/{id}/unlock", _ => FakeServer.Answer(204))
            .On("POST", "/auth/sign-out", _ => FakeServer.Answer(204));

    /// <summary>A store signed in at the fake server's https address.</summary>
    public static MemoryStore SignedInStore(string server = Https + "/", string? pin = null, string token = "device-token")
    {
        var store = new MemoryStore();
        store.Set("server", server);
        store.Set("server-pin", pin);
        store.SetSecret("token", token);
        return store;
    }

    public static AppSession Session(Network network, IAppStore? store = null, ClientInfo? client = null, TimeProvider? time = null,
        Func<string, int, CancellationToken, Task<string>>? probe = null)
    {
        store ??= new MemoryStore();
        return new(client ?? Windows, store, Replicas(store), network, time)
        {
            Probe = probe ?? ((_, _, _) => Task.FromException<string>(new IOException("No handshake."))),
        };
    }

    private static readonly ConditionalWeakTable<IAppStore, string> Devices = [];

    /// <summary>The replica folder of the device whose store this is: every session on one store shares it, as launches of one app do.</summary>
    public static string Replicas(IAppStore store) => Devices.GetValue(store, _ => Scratch.Lasting());

    public static Guid ActiveId(string set = "current") =>
        JsonDocument.Parse(Contract.Read(set, "getMe.json")).RootElement.GetProperty("activeProfileId").GetGuid();

    public static Guid KidId(string set = "current") =>
        JsonDocument.Parse(Contract.Read(set, "getMe.json")).RootElement.GetProperty("profiles").EnumerateArray()
            .First(p => p.GetProperty("name").GetString() == "Kit").GetProperty("id").GetGuid();

    public static HttpResponseMessage TooOld() => FakeServer.Refusal(426, "client_too_old", "Update the app.");

    public static AuthenticationHeaderValue? Authorization(this Sent sent) => sent.Request.Headers.Authorization;
}
