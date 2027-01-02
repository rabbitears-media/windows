using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Requests;

/// <summary>
/// Requests' Browse: TMDB's rows of titles to ask for, each marked with what the library and the
/// requests say of it, or what a typed search finds, Movies then TV. A pause of
/// <see cref="SearchViewModel.Debounce"/> after the last key searches; an answer to an older
/// text, or to a search a newer read has overtaken, is dropped. A blank box shows the rows. A row
/// the server has no titles for is left out.
/// </summary>
public sealed partial class RequestsBrowseViewModel : RequestsScreenViewModel
{
    private CancellationTokenSource? typing;
    private int reads;

    public RequestsBrowseViewModel(SignedIn signedIn) : base(signedIn)
    {
    }

    /// <summary>The text typed; setting it searches after the pause.</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = "";

    /// <summary>The rows, or the results' Movies and TV, each with the tiles under it.</summary>
    public ObservableCollection<CardSection> Sections { get; } = [];

    /// <summary>A search is under way (after the pause, until it answers).</summary>
    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    /// <summary>Why the last search failed; null once one answers.</summary>
    [ObservableProperty]
    public partial string? SearchError { get; private set; }

    /// <summary>"Nothing matches “dune”." once a search found nothing; null otherwise.</summary>
    [ObservableProperty]
    public partial string? NoResultsText { get; private set; }

    [RelayCommand]
    public void OpenMine() => signedIn.Navigator.Go(new MyRequestsRoute());

    partial void OnQueryChanged(string value)
    {
        typing?.Cancel();
        typing = new CancellationTokenSource();
        _ = TypedAsync(value.Trim(), typing.Token);
    }

    protected override Task ReadAsync(CancellationToken cancel) => ShowAsync(Query.Trim(), cancel, fails: true);

    public override void Dispose()
    {
        typing?.Cancel();
        base.Dispose();
    }

    private async Task TypedAsync(string text, CancellationToken cancel)
    {
        if (!Offered(signedIn)) return;
        try
        {
            if (text.Length > 0) await Task.Delay(SearchViewModel.Debounce, signedIn.Time, cancel);
            await ShowAsync(text, cancel, fails: false);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Reads the rows (blank text) or the titles text finds and shows them, unless a newer read has
    /// begun. A failed read is thrown for the screen's own error when fails, else said as the search's.
    /// </summary>
    private async Task ShowAsync(string text, CancellationToken cancel, bool fails)
    {
        var mine = Interlocked.Increment(ref reads);
        IsSearching = text.Length > 0;
        try
        {
            var sections = text.Length == 0 ? await RowsAsync(cancel) : await FoundAsync(text, cancel);
            if (mine != reads || cancel.IsCancellationRequested) return;
            Sections.Patch(sections, s => s.Key);
            NoResultsText = text.Length > 0 && sections.Count == 0 ? RequestsText.NothingMatches(text) : null;
            SearchError = null;
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            if (mine != reads || cancel.IsCancellationRequested) return;
            if (e is ApiFailure f && RequestsOff(f)) return;
            if (fails) throw;
            SearchError = e is ApiFailure { Code: "upstream_unavailable" } ? RequestsText.SearchUnavailable : Describe(e);
        }
        finally
        {
            if (mine == reads) IsSearching = false;
        }
    }

    private async Task<List<CardSection>> RowsAsync(CancellationToken cancel)
    {
        var rows = await signedIn.Api.Discover.GetAsync(cancellationToken: cancel);
        var feeds = (rows?.Rows ?? []).Where(r => r.Id is not null).ToList();
        var openable = await RequestCards.OpenableAsync(signedIn.Sync, signedIn.ProfileId, feeds.SelectMany(r => r.Titles ?? []).Select(t => t.ItemId));
        return [.. feeds
            .Select(r => new CardSection(r.Id!, RequestsText.RowLabel(r.Id!), (r.Titles ?? []).Select(t => RequestCards.Of(t, openable)).OfType<Card>().ToList()))
            .Where(s => s.Cards.Count > 0)];
    }

    private async Task<List<CardSection>> FoundAsync(string text, CancellationToken cancel)
    {
        var page = await signedIn.Api.Discover.Search.GetAsync(q => q.QueryParameters.Q = text, cancel);
        var titles = page?.Titles ?? [];
        var openable = await RequestCards.OpenableAsync(signedIn.Sync, signedIn.ProfileId, titles.Select(t => t.ItemId));
        List<CardSection> sections =
        [
            new("movies", RequestsText.Movies, Cards(titles, TitleKind.Movie, openable)),
            new("tv", RequestsText.Tv, Cards(titles, TitleKind.Show, openable)),
        ];
        return [.. sections.Where(s => s.Cards.Count > 0)];
    }

    private static List<Card> Cards(List<DiscoverTitle> titles, TitleKind kind, HashSet<Guid> openable) =>
        [.. titles.Where(t => t.Kind == kind).Select(t => RequestCards.Of(t, openable)).OfType<Card>()];
}
