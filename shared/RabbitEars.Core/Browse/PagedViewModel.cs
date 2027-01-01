using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RabbitEars.Core.Browse;

/// <summary>
/// A grid of cards read a page at a time as it is scrolled: the page binds <see cref="Items"/> and
/// calls <see cref="LoadMoreAsync"/> when it nears the end while <see cref="HasMore"/>. A reload reads
/// again as many pages as are shown and patches them in place.
/// </summary>
public abstract partial class PagedViewModel : ScreenViewModel, IPaged
{
    /// <summary>Titles asked for per page.</summary>
    public const int PageSize = 60;

    private readonly CancellationTokenSource disposed = new();
    private int epoch;
    private Task? loadingMore;
    private bool restart;
    private int? next;

    public ObservableCollection<Card> Items { get; } = [];

    [ObservableProperty]
    public partial bool HasMore { get; private set; }

    /// <summary>Why the last page could not be added; null once one is. The first page's failure is <see cref="ScreenViewModel.Error"/>.</summary>
    [ObservableProperty]
    public partial string? MoreError { get; private set; }

    /// <summary>One page from <paramref name="offset"/>: its cards, and where the next begins (null after the last).</summary>
    protected abstract Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel);

    /// <summary>Called as a reload begins, before its first page.</summary>
    protected virtual void Reloading()
    {
    }

    /// <summary>Starts over from the first page, as after a filter changed; what is shown stays until it arrives.</summary>
    protected void Restart()
    {
        restart = true;
        _ = ReloadAsync();
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        epoch++;
        Reloading();
        var want = restart ? 1 : Math.Max(Items.Count, 1);
        restart = false;
        var cards = new List<Card>();
        int? at = 0;
        while (at is { } offset && cards.Count < want)
        {
            var (page, following) = await FetchAsync(offset, cancel);
            cards.AddRange(page.Where(c => cards.All(k => k.Key != c.Key)));
            at = following is { } n && n > offset ? n : null;
        }
        Items.Patch(cards, c => c.Key);
        next = at;
        HasMore = at is not null;
        MoreError = null;
    }

    /// <summary>Reads the next page; while one is being read, the same call waits for it.</summary>
    public Task LoadMoreAsync() => loadingMore is { IsCompleted: false } reading ? reading : loadingMore = ReadMoreAsync();

    /// <summary>Reads every page not read yet; a page that fails throws its <see cref="MoreError"/>.</summary>
    public async Task LoadAllAsync(CancellationToken cancel)
    {
        while (HasMore && !cancel.IsCancellationRequested && !disposed.IsCancellationRequested)
        {
            await LoadMoreAsync();
            if (MoreError is { } why) throw new Session.Shown(why);
        }
    }

    private async Task ReadMoreAsync()
    {
        if (next is not { } offset) return;
        var mine = epoch;
        MoreError = null;
        try
        {
            var (page, following) = await FetchAsync(offset, disposed.Token);
            if (mine != epoch) return;
            foreach (var card in page)
                if (Items.All(c => c.Key != card.Key)) Items.Add(card);
            next = following is { } n && n > offset ? n : null;
            HasMore = next is not null;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            if (mine == epoch) MoreError = Describe(e);
        }
    }

    public override void Dispose()
    {
        disposed.Cancel();
        base.Dispose();
    }
}
