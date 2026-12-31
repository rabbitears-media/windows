using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RabbitEars.Core.Music;

/// <summary>One page of a listing: its rows, the offset of the next page (null on the last) and, where the server counts, the listing's size.</summary>
public sealed record ListPage<TRow>(IReadOnlyList<TRow> Rows, int? Next, int? Total = null);

internal static class Pages
{
    /// <summary>Every row of a listing, a page at a time; read takes an offset and answers the rows and the next offset.</summary>
    public static async Task<List<T>> AllAsync<T>(Func<int, Task<(List<T>? Rows, int? Next)>> read)
    {
        var all = new List<T>();
        int? offset = 0;
        while (offset is { } at)
        {
            var (rows, next) = await read(at);
            all.AddRange(rows ?? []);
            offset = Forward(at, next);
        }
        return all;
    }

    /// <summary>The next offset, or null once a page does not move forward: a server that answered its own offset again would loop.</summary>
    public static int? Forward(int offset, int? next) => next > offset ? next : null;
}

/// <summary>
/// A listing a virtualized list or grid reads a page at a time as it scrolls (LoadMoreAsync). A new
/// listing replaces the rows only once its first page arrives, and an answer for a listing since
/// replaced is dropped. A refresh re-reads as many rows as show and patches them in place.
/// </summary>
public sealed partial class PagedList<TRow>(Func<TRow, string> key) : ObservableObject, IPaged
{
    private Func<int, CancellationToken, Task<ListPage<TRow>>>? fetch;
    private int? next;
    private int generation;
    private bool loading;

    public ObservableCollection<TRow> Items { get; } = [];

    [ObservableProperty]
    public partial bool HasMore { get; private set; }

    /// <summary>The listing's size, once a page has said it; YouTube's listings never do.</summary>
    [ObservableProperty]
    public partial int? Total { get; private set; }

    /// <summary>Why the last LoadMoreAsync failed; the next call tries that page again.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Rows in the listing: its total where known, else those read so far.</summary>
    public int Count => Total ?? Items.Count;

    internal async Task StartAsync(Func<int, CancellationToken, Task<ListPage<TRow>>> listing, CancellationToken cancel)
    {
        var mine = ++generation;
        fetch = listing;
        loading = true;
        try
        {
            var page = await listing(0, cancel);
            if (mine != generation) return;
            Items.Patch(page.Rows, key);
            Settle(Pages.Forward(0, page.Next), page.Total);
        }
        finally
        {
            if (mine == generation) loading = false;
        }
    }

    internal async Task RefreshAsync(CancellationToken cancel)
    {
        if (fetch is not { } listing) return;
        var mine = ++generation;
        loading = true;
        try
        {
            var rows = new List<TRow>();
            int? at = 0;
            int? total = null;
            var wanted = Math.Max(Items.Count, 1);
            while (at is { } offset && rows.Count < wanted)
            {
                var page = await listing(offset, cancel);
                rows.AddRange(page.Rows);
                (at, total) = (Pages.Forward(offset, page.Next), page.Total);
            }
            if (mine != generation) return;
            Items.Patch(rows.DistinctBy(key).ToList(), key);
            Settle(at, total);
        }
        finally
        {
            if (mine == generation) loading = false;
        }
    }

    public async Task LoadMoreAsync()
    {
        if (loading || next is not { } offset || fetch is not { } listing) return;
        var mine = generation;
        loading = true;
        try
        {
            var page = await listing(offset, CancellationToken.None);
            if (mine != generation) return;
            Append(offset, page);
        }
        catch (Exception e) when (mine == generation)
        {
            Error = ScreenViewModel.Describe(e);
        }
        finally
        {
            if (mine == generation) loading = false;
        }
    }

    /// <summary>Reads every page not read yet, as a queue of the whole listing needs; a failure throws.</summary>
    internal async Task LoadAllAsync(CancellationToken cancel)
    {
        var mine = generation;
        while (next is { } offset && fetch is { } listing && mine == generation)
        {
            var page = await listing(offset, cancel);
            if (mine != generation) return;
            Append(offset, page);
        }
    }

    private void Append(int offset, ListPage<TRow> page)
    {
        // A row added or removed since the last page shifts the offsets: a row may come twice.
        var held = Items.Select(key).ToHashSet();
        foreach (var row in page.Rows)
            if (held.Add(key(row))) Items.Add(row);
        Settle(Pages.Forward(offset, page.Next), page.Total);
    }

    private void Settle(int? nextOffset, int? total)
    {
        next = nextOffset;
        HasMore = nextOffset is not null;
        Total = total;
        Error = null;
        OnPropertyChanged(nameof(Count));
    }
}
