using System.Text.RegularExpressions;
using RabbitEars.Api.Models;
using RabbitEars.Core.Together;

namespace RabbitEars.Core.Tests.Together;

/// <summary>Watch together as the spec has the server answer it, with the profiles and clock the tests share.</summary>
internal static partial class Room
{
    public const string Id = "01a2cbfa-0000-7000-8000-0000000000a1";
    public const string Item = "01a2d45c-7105-70d4-9cd6-001ab393370e";
    public const string HoldId = "01a2cbfa-0000-7000-8000-0000000000b1";
    public static readonly Guid Me = Guid.Parse("01a2d45c-70be-7269-8fa1-7139b049beed");
    public const string Helga = "01a2cbfa-0000-7000-8000-0000000000c1";
    public const string Jason = "01a2cbfa-0000-7000-8000-0000000000c2";
    public static readonly DateTimeOffset Start = new(2026, 12, 31, 18, 0, 0, TimeSpan.Zero);
    public static readonly long StartMs = Start.ToUnixTimeMilliseconds();

    public static Me Profile() => new() { ActiveProfileId = Me, Profiles = [new Account { Id = Me, Name = "Alex", Autoplay = true }] };

    public static string Member(string id, string name, string device = "Living Room", bool thisDevice = false, string joined = "2026-12-31T17:58:00Z") => $$"""
        {"accountId":"{{id}}","name":"{{name}}","color":"#2E6B5B","role":"guest","deviceName":"{{device}}","platform":"tvos","present":true,"joinedAt":"{{joined}}","thisDevice":{{(thisDevice ? "true" : "false")}}}
        """;

    public static string Mine => Member(Me.ToString(), "Alex", "Test Device", thisDevice: true, joined: "2026-12-31T17:59:00Z");

    public static string HelgaMember => Member(Helga, "Helga");

    public static string JasonMember => Member(Jason, "Jason", "Den");

    public static string Hold(long positionMs, string devices) => $$"""{"id":"{{HoldId}}","positionMs":{{positionMs}},"devices":[{{devices}}]}""";

    public static string HoldDevice(string id, string name, string status, bool thisDevice = false) =>
        $$"""{"accountId":"{{id}}","name":"{{name}}","status":"{{status}}","thisDevice":{{(thisDevice ? "true" : "false")}}}""";

    /// <summary>A WatchTogether with every required field; effectiveAtMs and serverTimeMs are ms after Start.</summary>
    public static string State(int version, bool playing = false, long positionMs = 0, long at = 0, long serverAt = 0, string status = "joined",
        bool started = true, string? members = null, string? hold = null, string more = "") => $$"""
        {"id":"{{Id}}","itemId":"{{Item}}","kind":"movie","title":"Dune","status":"{{status}}","started":{{(started ? "true" : "false")}},
         "members":[{{members ?? Mine + "," + HelgaMember}}],
         "joinBy":"2026-12-31T18:03:00Z","joinMsLeft":0,"playing":{{(playing ? "true" : "false")}},"positionMs":{{positionMs}},"version":{{version}},
         "serverTime":"2026-12-31T18:00:00Z","openedAt":"2026-12-31T17:58:00Z","serverTimeMs":{{StartMs + serverAt}},
         "effectiveAtMs":{{StartMs + at}},"effectivePositionMs":{{positionMs}}{{(hold is null ? "" : ",\"hold\":" + hold)}}{{more}}}
        """;

    [GeneratedRegex(@"afterVersion=(\d+)")]
    private static partial Regex AfterVersion();

    public static int? After(Sent s) => AfterVersion().Match(s.Query) is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
}

/// <summary>
/// The server's shared state of one Watch together: a poll without afterVersion answers at once, one
/// with it waits until a later version is set. State and readiness answer with what the test sets.
/// </summary>
internal sealed class SharedState
{
    private readonly Lock gate = new();
    private string json;
    private int version;
    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SharedState(FakeServer server, string json, int version)
    {
        this.json = json;
        this.version = version;
        server.OnAsync("GET", "/watch-together/{id}", PollAsync)
            .On("PUT", "/watch-together/{id}/state", _ => FakeServer.Answer(200, Json))
            .On("PUT", "/watch-together/{id}/readiness", _ => FakeServer.Answer(200, Json))
            .On("DELETE", "/watch-together/{id}", _ => FakeServer.Answer(204));
    }

    public string Json
    {
        get
        {
            lock (gate) return json;
        }
    }

    /// <summary>A change every held poll hears.</summary>
    public void Set(string next, int nextVersion)
    {
        TaskCompletionSource was;
        lock (gate)
        {
            json = next;
            version = nextVersion;
            was = changed;
            changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        was.SetResult();
    }

    private async Task<HttpResponseMessage> PollAsync(Sent s)
    {
        var after = Room.After(s);
        while (true)
        {
            Task wait;
            lock (gate)
            {
                if (after is not { } a || version > a) return FakeServer.Answer(200, json);
                wait = changed.Task;
            }
            await wait;
        }
    }
}

/// <summary>A player that does what it is told at once.</summary>
internal sealed class FakeSyncPlayer : ISyncPlayer
{
    public bool Paused { get; set; } = true;

    public long PositionMs { get; set; }

    public bool Transcoding { get; set; }

    public Loaded Loaded { get; set; } = Loaded.Ready;

    public List<long> Seeks { get; } = [];

    public List<(long Ms, long Drift)> Jumps { get; } = [];

    public List<string?> Endings { get; } = [];

    public void Play() => Paused = false;

    public void Pause() => Paused = true;

    public void Seek(long ms)
    {
        Seeks.Add(ms);
        PositionMs = ms;
    }

    public void Jumped(long ms, long driftMs) => Jumps.Add((ms, driftMs));

    public void Ended(string? notice) => Endings.Add(notice);
}
