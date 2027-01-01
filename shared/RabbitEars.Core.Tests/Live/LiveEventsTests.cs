using System.Collections.Concurrent;
using RabbitEars.Api.Models;
using RabbitEars.Core.Live;

namespace RabbitEars.Core.Tests.Live;

public class LiveEventsTests
{
    private const string Item = "01a2c383-69c0-7334-b203-6708b6b81ee6";
    private const string Other = "01a2c383-69c0-7334-b203-6708b6b81ee7";

    /// <summary>A server that answers each poll with the next page, then holds.</summary>
    private static (FakeServer Server, ConcurrentQueue<string> Afters) Paged(params string[] pages)
    {
        var queue = new Queue<string>(pages);
        var afters = new ConcurrentQueue<string>();
        var server = new FakeServer().OnAsync("GET", "/events", async sent =>
        {
            afters.Enqueue(System.Web.HttpUtility.ParseQueryString(sent.Query)["after"] ?? "");
            string? page;
            lock (queue) page = queue.Count > 0 ? queue.Dequeue() : null;
            if (page is null) await Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken);
            return FakeServer.Answer(200, page);
        });
        return (server, afters);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }

    [Fact]
    public async Task FollowersHearOnlyTheirKindAndPollsContinueFromTheCursor()
    {
        var (server, afters) = Paged(
            """{"cursor":"c1","resync":false,"events":[]}""",
            $$"""{"cursor":"c2","resync":false,"events":[{"kind":"watch_state","itemId":"{{Item}}"},{"kind":"playlist","playlistId":"{{Other}}"},{"kind":"someday","itemId":"{{Item}}"}]}""");
        var live = new LiveEvents(server.Connect().Api);
        var heard = new List<Event>();
        using var follow = live.On(EventKind.Watch_state, heard.Add);
        live.Start();
        await Until(() => afters.Count == 3);
        live.Stop();
        Assert.Equal(["", "c1", "c2"], afters);
        Assert.Equal(Guid.Parse(Item), Assert.Single(heard).ItemId);
        Assert.Contains("kinds=library", server.Requests[0].Query);
        Assert.Contains("kinds=request", server.Requests[0].Query);
    }

    [Fact]
    public async Task AHoldPassesOverTheEchoOfThisDevicesOwnChange()
    {
        var (server, afters) = Paged(
            """{"cursor":"c1","resync":false,"events":[]}""",
            $$"""{"cursor":"c2","resync":false,"events":[{"kind":"watch_state","itemId":"{{Item}}"},{"kind":"watch_state","itemId":"{{Other}}"}]}""");
        var live = new LiveEvents(server.Connect().Api);
        var heard = new List<Guid?>();
        using var follow = live.On(EventKind.Watch_state, e => heard.Add(e.ItemId));
        live.Hold(EventKind.Watch_state, Guid.Parse(Item));
        live.Start();
        await Until(() => afters.Count == 3);
        live.Stop();
        Assert.Equal([Guid.Parse(Other)], heard);
    }

    [Fact]
    public async Task ResyncIsRaisedOnlyForACursorThatCouldNotContinue()
    {
        var (server, afters) = Paged(
            """{"cursor":"c1","resync":true,"events":[]}""",
            """{"cursor":"c2","resync":true,"events":[]}""");
        var live = new LiveEvents(server.Connect().Api);
        var resyncs = 0;
        using var follow = live.OnResync(() => resyncs++);
        live.Start();
        await Until(() => afters.Count == 3);
        live.Stop();
        Assert.Equal(1, resyncs);
    }

    [Fact]
    public void AFailedPollWaitsLongerEachTimeUpToAMinute()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), LiveEvents.Delay(1));
        Assert.Equal(TimeSpan.FromSeconds(2), LiveEvents.Delay(2));
        Assert.Equal(TimeSpan.FromSeconds(32), LiveEvents.Delay(6));
        Assert.Equal(TimeSpan.FromMinutes(1), LiveEvents.Delay(7));
        Assert.Equal(TimeSpan.FromMinutes(1), LiveEvents.Delay(40));
    }
}
