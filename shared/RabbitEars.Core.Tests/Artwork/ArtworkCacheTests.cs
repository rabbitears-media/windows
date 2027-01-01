using RabbitEars.Core.Artwork;
using RabbitEars.Core.Server;
using RabbitEars.Core.Tests.Session;
using RabbitEars.Core.Tests.Sync;

namespace RabbitEars.Core.Tests.Artwork;

public class ArtworkCacheTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed class Origin
    {
        public int Calls;
        public readonly List<string> Urls = [];
        public Func<string, CancellationToken, Task<byte[]>> Answer = (url, _) => Task.FromResult(new byte[url.Length]);

        public Task<byte[]> Fetch(string url, CancellationToken cancel)
        {
            Interlocked.Increment(ref Calls);
            lock (Urls) Urls.Add(url);
            return Answer(url, cancel);
        }
    }

    private static ArtworkCache Cache(Origin origin, long max = 1000) => new(origin.Fetch, max);

    [Fact]
    public async Task KeepsWhatItFetched()
    {
        var origin = new Origin();
        var cache = Cache(origin);
        var first = await cache.GetAsync("/a", Cancel);
        var second = await cache.GetAsync("/a", Cancel);
        Assert.Same(first, second);
        Assert.Equal(1, origin.Calls);
        Assert.True(cache.TryGet("/a", out var held));
        Assert.Same(first, held);
        Assert.False(cache.TryGet("/b", out _));
    }

    [Fact]
    public async Task SharesOneFetchBetweenConcurrentCallers()
    {
        var release = new TaskCompletionSource<byte[]>();
        var origin = new Origin { Answer = (_, _) => release.Task };
        var cache = Cache(origin);
        var calls = Enumerable.Range(0, 5).Select(_ => cache.GetAsync("/a", Cancel)).ToArray();
        release.SetResult([1, 2, 3]);
        var all = await Task.WhenAll(calls);
        Assert.Equal(1, origin.Calls);
        Assert.All(all, bytes => Assert.Same(all[0], bytes));
    }

    [Fact]
    public async Task EvictsTheLeastRecentlyUsedPastItsBound()
    {
        var origin = new Origin { Answer = (_, _) => Task.FromResult(new byte[400]) };
        var cache = Cache(origin, 1000);
        await cache.GetAsync("/a", Cancel);
        await cache.GetAsync("/b", Cancel);
        Assert.True(cache.TryGet("/a", out _)); // a is now newer than b
        await cache.GetAsync("/c", Cancel);
        Assert.True(cache.TryGet("/a", out _));
        Assert.False(cache.TryGet("/b", out _));
        Assert.True(cache.TryGet("/c", out _));
    }

    [Fact]
    public async Task EvictsUntilTheTotalFitsWhenOneBigImageArrives()
    {
        var sizes = new Dictionary<string, int> { ["/a"] = 300, ["/b"] = 300, ["/c"] = 300, ["/big"] = 900 };
        var origin = new Origin { Answer = (url, _) => Task.FromResult(new byte[sizes[url]]) };
        var cache = Cache(origin, 1000);
        foreach (var url in new[] { "/a", "/b", "/c", "/big" }) await cache.GetAsync(url, Cancel);
        Assert.True(cache.TryGet("/big", out _));
        Assert.False(cache.TryGet("/a", out _));
        Assert.False(cache.TryGet("/b", out _));
        Assert.False(cache.TryGet("/c", out _));
    }

    [Fact]
    public async Task ReturnsButDoesNotKeepAnImageLargerThanItsBound()
    {
        var origin = new Origin { Answer = (_, _) => Task.FromResult(new byte[2000]) };
        var cache = Cache(origin, 1000);
        Assert.Equal(2000, (await cache.GetAsync("/a", Cancel)).Length);
        Assert.False(cache.TryGet("/a", out _));
    }

    [Fact]
    public async Task DoesNotKeepAFailure()
    {
        var origin = new Origin { Answer = (_, _) => Task.FromException<byte[]>(new InvalidOperationException("boom")) };
        var cache = Cache(origin);
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync("/a", Cancel));
        origin.Answer = (_, _) => Task.FromResult(new byte[] { 9 });
        Assert.Equal([9], await cache.GetAsync("/a", Cancel));
        Assert.Equal(2, origin.Calls);
    }

    [Fact]
    public async Task GivesEveryWaiterOfAFailedFetchItsFailure()
    {
        var release = new TaskCompletionSource<byte[]>();
        var origin = new Origin { Answer = (_, _) => release.Task };
        var cache = Cache(origin);
        var a = cache.GetAsync("/a", Cancel);
        var b = cache.GetAsync("/a", Cancel);
        release.SetException(new InvalidOperationException("boom"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => a);
        await Assert.ThrowsAsync<InvalidOperationException>(() => b);
        Assert.Equal(1, origin.Calls);
    }

    [Fact]
    public async Task ACallersCancellationEndsOnlyItsOwnWait()
    {
        var release = new TaskCompletionSource<byte[]>();
        var fetchCancelled = false;
        var origin = new Origin { Answer = (_, c) => { c.Register(() => fetchCancelled = true); return release.Task; } };
        var cache = Cache(origin);
        using var leaving = new CancellationTokenSource();
        var gone = cache.GetAsync("/a", leaving.Token);
        var stays = cache.GetAsync("/a", Cancel);
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gone);
        Assert.False(fetchCancelled);
        release.SetResult([7]);
        Assert.Equal([7], await stays);
        Assert.Equal(1, origin.Calls);
        Assert.True(cache.TryGet("/a", out _));
    }

    [Fact]
    public async Task CancelsTheFetchWhenNobodyWaitsAndFetchesAgainForTheNextCaller()
    {
        var fetches = 0;
        var started = new TaskCompletionSource();
        var cancelled = new TaskCompletionSource();
        var origin = new Origin
        {
            Answer = (_, c) =>
            {
                if (Interlocked.Increment(ref fetches) > 1) return Task.FromResult(new byte[] { 5 });
                c.Register(() => cancelled.SetResult());
                started.SetResult();
                return Task.Delay(Timeout.Infinite, c).ContinueWith(_ => Array.Empty<byte>(), TaskContinuationOptions.None);
            },
        };
        var cache = Cache(origin);
        using var leaving = new CancellationTokenSource();
        var gone = cache.GetAsync("/a", leaving.Token);
        await started.Task;
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gone);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), Cancel);
        Assert.False(cache.TryGet("/a", out _));
        Assert.Equal([5], await cache.GetAsync("/a", Cancel));
        Assert.Equal(2, origin.Calls);
    }

    [Fact]
    public async Task AnAlreadyCancelledCallerNeverStartsAWait()
    {
        var release = new TaskCompletionSource<byte[]>();
        var origin = new Origin { Answer = (_, _) => release.Task };
        var cache = Cache(origin);
        var live = cache.GetAsync("/a", Cancel);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.GetAsync("/a", new CancellationToken(true)));
        release.SetResult([1]);
        Assert.Equal([1], await live);
    }

    [Fact]
    public async Task FetchesThroughTheConnectionWithItsToken()
    {
        var server = new FakeServer();
        server.On("GET", "/artwork/posters/p.jpg", _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([1, 2, 3, 4]),
        });
        using var connection = server.Connect("tok");
        var cache = new ArtworkCache(connection);
        Assert.Equal([1, 2, 3, 4], await cache.GetAsync("/api/v2/artwork/posters/p.jpg", Cancel));
        Assert.Equal("Bearer tok", server.Requests.Single().Request.Headers.Authorization?.ToString());
    }

    [Fact]
    public async Task ThrowsTheApiFailureOfAnErrorAnswerAndKeepsNothing()
    {
        var server = new FakeServer();
        using var connection = server.Connect();
        var cache = new ArtworkCache(connection);
        var failure = await Assert.ThrowsAsync<ApiFailure>(() => cache.GetAsync("/api/v2/artwork/posters/gone.jpg", Cancel));
        Assert.Equal(404, failure.Status);
        Assert.False(cache.TryGet("/api/v2/artwork/posters/gone.jpg", out _));
    }

    private static HttpResponseMessage Image(byte[] bytes) => new(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    [Fact]
    public async Task WhatWasFetchedIsKeptOnTheShelfForWhenTheServerCannotBeReached()
    {
        var shelf = new ArtworkShelf(Scratch.Lasting());
        var server = new FakeServer().On("GET", "/artwork/posters/p.jpg", _ => Image([1, 2, 3]));
        using (var online = server.Connect())
            Assert.Equal([1, 2, 3], await new ArtworkCache(online, shelf).GetAsync("/api/v2/artwork/posters/p.jpg", Cancel));
        using var offline = new ServerConnection(FakeServer.Endpoint, FakeServer.Client, "device-token", new Network());
        var cache = new ArtworkCache(offline, shelf);

        Assert.Equal([1, 2, 3], await cache.GetAsync("/api/v2/artwork/posters/p.jpg", Cancel));
        // Not kept in memory, so the server's own copy is fetched once it answers.
        Assert.False(cache.TryGet("/api/v2/artwork/posters/p.jpg", out _));
        await Assert.ThrowsAsync<HttpRequestException>(() => cache.GetAsync("/api/v2/artwork/posters/other.jpg", Cancel));
    }

    [Fact]
    public async Task ImageTheServerNoLongerHasIsMissingWhateverTheShelfKept()
    {
        var shelf = new ArtworkShelf(Scratch.Lasting());
        shelf.Write("/api/v2/artwork/posters/gone.jpg", [1, 2, 3]);
        using var connection = new FakeServer().Connect();

        var failure = await Assert.ThrowsAsync<ApiFailure>(() => new ArtworkCache(connection, shelf).GetAsync("/api/v2/artwork/posters/gone.jpg", Cancel));

        Assert.Equal(404, failure.Status);
    }

    [Fact]
    public void TheShelfLetsTheLeastRecentlyKeptGoPastItsBound()
    {
        var shelf = new ArtworkShelf(Scratch.Lasting(), maxBytes: 1000);
        shelf.Write("/a", new byte[400]);
        shelf.Write("/b", new byte[400]);
        shelf.Write("/a", new byte[400]);
        shelf.Write("/c", new byte[400]);

        Assert.Null(shelf.Read("/b"));
        Assert.NotNull(shelf.Read("/a"));
        Assert.NotNull(shelf.Read("/c"));
        Assert.Equal(800, Directory.GetFiles(shelf.Folder).Sum(f => new FileInfo(f).Length));
    }
}
