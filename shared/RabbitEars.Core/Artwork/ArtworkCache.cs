using RabbitEars.Core.Server;

namespace RabbitEars.Core.Artwork;

/// <summary>
/// The artwork bytes of one server, kept in memory up to a bound on their total size, least
/// recently used out first. Concurrent requests for one address share a single fetch, which is
/// cancelled when no caller still waits for it. A failed fetch is not kept. With a shelf, what
/// is fetched is kept on disk too, and answers any failure but the server's 404, as offline; past
/// the shelf, so does the copy kept with a download, at whatever width was asked.
/// </summary>
public sealed class ArtworkCache
{
    public const long DefaultMaxBytes = 96L * 1024 * 1024;

    private sealed class Flight(CancellationTokenSource cancel)
    {
        public CancellationTokenSource Cancel { get; } = cancel;
        public Task<byte[]> Task { get; set; } = null!;
        public int Waiters { get; set; }
    }

    private readonly Func<string, CancellationToken, Task<byte[]>> fetch;
    private readonly long maxBytes;
    private readonly ArtworkShelf? shelf;
    private readonly Func<string, byte[]?>? downloaded;
    private readonly object gate = new();
    private readonly LinkedList<(string Url, byte[] Bytes)> recency = new();
    private readonly Dictionary<string, LinkedListNode<(string Url, byte[] Bytes)>> kept = [];
    private readonly Dictionary<string, Flight> flights = [];
    private long total;

    /// <param name="downloaded">The artwork kept with the downloads, by address; null where nothing downloads.</param>
    public ArtworkCache(ServerConnection connection, ArtworkShelf? shelf = null, long maxBytes = DefaultMaxBytes, Func<string, byte[]?>? downloaded = null)
        : this(connection.GetBytesAsync, maxBytes, shelf, downloaded)
    {
    }

    internal ArtworkCache(Func<string, CancellationToken, Task<byte[]>> fetch, long maxBytes, ArtworkShelf? shelf = null, Func<string, byte[]?>? downloaded = null)
    {
        this.fetch = fetch;
        this.maxBytes = maxBytes;
        this.shelf = shelf;
        this.downloaded = downloaded;
    }

    /// <summary>The bytes already in memory, so a tile can show at once; false when it has to wait.</summary>
    public bool TryGet(string url, out byte[] bytes)
    {
        lock (gate)
        {
            if (kept.TryGetValue(url, out var node))
            {
                Touch(node);
                bytes = node.Value.Bytes;
                return true;
            }
        }
        bytes = [];
        return false;
    }

    /// <summary>
    /// The bytes at a server-relative address. The array is shared: never write to it. Throws
    /// <see cref="ApiFailure"/> for an error answer and <see cref="OperationCanceledException"/>
    /// when <paramref name="cancel"/> ends this wait, which leaves other callers' waits alone.
    /// </summary>
    public Task<byte[]> GetAsync(string url, CancellationToken cancel)
    {
        Flight flight;
        lock (gate)
        {
            if (kept.TryGetValue(url, out var node))
            {
                Touch(node);
                return Task.FromResult(node.Value.Bytes);
            }
            if (!flights.TryGetValue(url, out flight!))
            {
                flight = new Flight(new CancellationTokenSource());
                flights[url] = flight;
                var started = flight;
                // Task.Run: a fetch that completes at once must not re-enter the lock held here.
                flight.Task = Task.Run(() => Run(url, started));
            }
            flight.Waiters++;
        }
        return Wait(url, flight, cancel);
    }

    private async Task<byte[]> Wait(string url, Flight flight, CancellationToken cancel)
    {
        try
        {
            return await flight.Task.WaitAsync(cancel);
        }
        finally
        {
            lock (gate)
            {
                if (--flight.Waiters == 0 && !flight.Task.IsCompleted)
                {
                    // Nobody waits: stop the fetch, and let the next caller start a fresh one.
                    if (flights.TryGetValue(url, out var current) && current == flight) flights.Remove(url);
                    flight.Cancel.Cancel();
                }
            }
        }
    }

    private async Task<byte[]> Run(string url, Flight flight)
    {
        try
        {
            byte[] bytes;
            try
            {
                bytes = await fetch(url, flight.Cancel.Token);
            }
            // The kept copy stands in until the server sends one again, so it is not kept in memory.
            catch (Exception e) when (!flight.Cancel.IsCancellationRequested && e is not ApiFailure { NotFound: true }
                && (shelf?.Read(url) ?? downloaded?.Invoke(url)) is { } kept)
            {
                return kept;
            }
            // A fetch nobody waits for any more is not kept, even when it finished regardless.
            flight.Cancel.Token.ThrowIfCancellationRequested();
            lock (gate) Keep(url, bytes);
            shelf?.Write(url, bytes);
            return bytes;
        }
        finally
        {
            lock (gate)
            {
                if (flights.TryGetValue(url, out var current) && current == flight) flights.Remove(url);
            }
        }
    }

    private void Keep(string url, byte[] bytes)
    {
        if (kept.Remove(url, out var old))
        {
            recency.Remove(old);
            total -= old.Value.Bytes.Length;
        }
        if (bytes.Length > maxBytes) return;
        kept[url] = recency.AddFirst((url, bytes));
        total += bytes.Length;
        while (total > maxBytes)
        {
            var last = recency.Last!;
            recency.RemoveLast();
            kept.Remove(last.Value.Url);
            total -= last.Value.Bytes.Length;
        }
    }

    private void Touch(LinkedListNode<(string Url, byte[] Bytes)> node)
    {
        recency.Remove(node);
        recency.AddFirst(node);
    }
}
