using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;

namespace RabbitEars.Core.Browse;

public enum LibrarySort { RecentlyAdded, Title, Released, LastWatched }

/// <summary>One entry of the sort menu; <see cref="Selected"/> marks the current one.</summary>
public sealed record SortChoice(LibrarySort Sort, string Title, bool Selected);

public sealed record GenreChoice(Guid Id, string Name);

/// <summary>One entry of the For pick: Anyone (null) or who a title is for.</summary>
public sealed record AudienceChoice(Audience? Audience, string Name);

/// <summary>
/// The titles of every library of one kind (Movies or TV), paged as they are scrolled. Recently added
/// and Title read pages in the server's own order; Released, Last watched, a reversed order and
/// Favorites need the whole list, so they read it once and page it from memory.
/// </summary>
public sealed partial class LibraryViewModel : PagedViewModel
{
    private static readonly AudienceChoice[] Audiences =
    [
        new(null, "Anyone"), new(Api.Models.Audience.Adults, "Adults"), new(Api.Models.Audience.Everyone, "Everyone"), new(Api.Models.Audience.Kids, "Kids"),
    ];

    private readonly SignedIn signedIn;
    private readonly ProfileValues values;
    private readonly WatchReader reader;
    private readonly bool tv;
    private readonly bool ready;
    private List<Item>? arranged;
    private Dictionary<Guid, Mark>? everything;

    public LibraryViewModel(SignedIn signedIn, LibraryRoute route)
    {
        this.signedIn = signedIn;
        values = new ProfileValues(signedIn);
        reader = new WatchReader(signedIn);
        tv = route.Kind == LibraryKind.Tv;
        Title = tv ? "TV" : "Movies";
        EmptyText = tv ? "No shows match." : "No movies match.";
        OffersUnwatched = signedIn.Features.Has(ServerFeatures.WatchStateFilters);
        OffersAudience = signedIn.Profile.Kind == AccountKind.Adult;
        // A stored sort this server no longer offers reads as the default, in its default direction.
        var stored = StoredSort();
        Sort = stored is { } sort && Offered(sort) ? sort : LibrarySort.RecentlyAdded;
        Reversed = stored is { } kept && Offered(kept) && values.Get(Key(".reversed")) == "true";
        ready = true;
        FollowLive(signedIn.Live, EventKind.Library, _ => true);
        Follow(signedIn.Live.On(EventKind.Watch_state, e =>
        {
            // A list ordered or filtered by watching reads again; any other only for a title it shows.
            if (OnlyWatched || Sort == LibrarySort.LastWatched || e.ItemId is { } id && Items.Any(c => c.Key == id.ToString())) Changed();
        }));
    }

    /// <summary>"Movies" or "TV".</summary>
    public string Title { get; }

    /// <summary>What to say under the filters while <see cref="Items"/> is empty and the first page has come: "No movies match."</summary>
    public string EmptyText { get; }

    /// <summary>Whether the Unwatched filter and the Last watched sort are offered: the server lists watch-state-filters.</summary>
    public bool OffersUnwatched { get; }

    /// <summary>Whether a view of the movie collections is offered: collections group movies, not shows.</summary>
    public bool OffersCollections => !tv;

    /// <summary>Whether the For pick is offered: the active profile is an adult.</summary>
    public bool OffersAudience { get; }

    public IReadOnlyList<AudienceChoice> AudienceChoices => Audiences;

    public IReadOnlyList<SortChoice> Sorts => Offering().Select(s => new SortChoice(s, SortTitle(s), s == Sort)).ToList();

    /// <summary>The genres of these titles, by name, for the Genre pick (its "Any genre" is GenreId null).</summary>
    public ObservableCollection<GenreChoice> Genres { get; } = [];

    public string AnyGenre => "Any genre";

    [ObservableProperty]
    public partial LibrarySort Sort { get; private set; }

    /// <summary>Whether the sort runs against its default direction: Title from Z to A, the rest oldest first.</summary>
    [ObservableProperty]
    public partial bool Reversed { get; private set; }

    [ObservableProperty]
    public partial bool Unwatched { get; set; }

    [ObservableProperty]
    public partial bool FavoritesOnly { get; set; }

    [ObservableProperty]
    public partial Guid? GenreId { get; set; }

    [ObservableProperty]
    public partial Audience? For { get; set; }

    /// <summary>How many filters are on, as the Filter button's badge counts them.</summary>
    public int FilterCount => (Unwatched ? 1 : 0) + (FavoritesOnly ? 1 : 0) + (GenreId is null ? 0 : 1) + (For is null ? 0 : 1);

    /// <summary>What is on, as a TV's Filter button says it: "Unwatched · Comedy", or "None".</summary>
    public string FilterSummary
    {
        get
        {
            var parts = new List<string?>
            {
                Unwatched ? "Unwatched" : null,
                FavoritesOnly ? "Favorites" : null,
                GenreId is { } id ? Genres.FirstOrDefault(g => g.Id == id)?.Name : null,
                For is { } who ? Audiences.First(a => a.Audience == who).Name : null,
            };
            return parts.Any(p => p is not null) ? Words.Join([.. parts]) : "None";
        }
    }

    private bool OnlyWatched => Unwatched;

    /// <summary>The current sort flips its direction; another starts in its own default one.</summary>
    [RelayCommand]
    private void ChooseSort(LibrarySort sort)
    {
        if (!Offered(sort)) return;
        var reversed = sort == Sort && !Reversed;
        Sort = sort;
        Reversed = reversed;
        values.Set(Key(""), char.ToLowerInvariant(sort.ToString()[0]) + sort.ToString()[1..]);
        values.Set(Key(".reversed"), reversed ? "true" : null);
        OnPropertyChanged(nameof(Sorts));
        Restart();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        (Unwatched, FavoritesOnly, GenreId, For) = (false, false, null, null);
    }

    partial void OnUnwatchedChanged(bool value) => FilterChanged();

    partial void OnFavoritesOnlyChanged(bool value) => FilterChanged();

    partial void OnGenreIdChanged(Guid? value) => FilterChanged();

    partial void OnForChanged(Audience? value) => FilterChanged();

    private void FilterChanged()
    {
        OnPropertyChanged(nameof(FilterCount));
        OnPropertyChanged(nameof(FilterSummary));
        if (ready) Restart();
    }

    private IEnumerable<LibrarySort> Offering() =>
        OffersUnwatched
            ? [LibrarySort.RecentlyAdded, LibrarySort.Title, LibrarySort.Released, LibrarySort.LastWatched]
            : [LibrarySort.RecentlyAdded, LibrarySort.Title, LibrarySort.Released];

    private bool Offered(LibrarySort sort) => Offering().Contains(sort);

    private static string SortTitle(LibrarySort sort) => sort switch
    {
        LibrarySort.Title => "Title",
        LibrarySort.Released => "Released",
        LibrarySort.LastWatched => "Last watched",
        _ => "Recently added",
    };

    private string Key(string suffix) => $"sort.{(tv ? "shows" : "movies")}{suffix}";

    private LibrarySort? StoredSort() => Enum.TryParse<LibrarySort>(values.Get(Key("")), ignoreCase: true, out var sort) && Enum.IsDefined(sort) ? sort : null;

    private ItemKind ItemKind => tv ? Api.Models.ItemKind.Show : Api.Models.ItemKind.Movie;

    private bool KidsOnly => For == Audience.Kids && signedIn.Profile.HideKidsContent == true;

    /// <summary>The list needs all of the titles in hand: a sort or filter the server does not do.</summary>
    private bool InMemory => FavoritesOnly || Reversed || Sort is LibrarySort.Released or LibrarySort.LastWatched;

    protected override void Reloading()
    {
        reader.Reset();
        arranged = null;
        everything = null;
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        await ReadGenresAsync(cancel);
        await base.LoadAsync(cancel);
    }

    private async Task ReadGenresAsync(CancellationToken cancel)
    {
        try
        {
            var all = await Pages.AllAsync<Genre>(async offset =>
            {
                var page = await signedIn.Api.Genres.GetAsync(q =>
                {
                    q.QueryParameters.Kind = tv ? AnyItemKind.Show : AnyItemKind.Movie;
                    q.QueryParameters.Limit = 200;
                    q.QueryParameters.Offset = offset;
                }, cancel);
                return (page?.Items, page?.NextOffset);
            }, cancel);
            // Names are unique ignoring case.
            Genres.Patch(all.Where(g => g.Id is not null && !string.IsNullOrEmpty(g.Name))
                .GroupBy(g => g.Name!.ToUpperInvariant()).Select(g => new GenreChoice(g.First().Id!.Value, g.First().Name!))
                .OrderBy(g => g.Name, StringComparer.InvariantCultureIgnoreCase).ToList(), g => g.Id);
            OnPropertyChanged(nameof(FilterSummary));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Genres are extra to the list: a read that fails leaves the pick as it was.
        }
    }

    protected override Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel) =>
        InMemory ? FromMemoryAsync(offset, cancel) : FromServerAsync(offset, cancel);

    private async Task<(IReadOnlyList<Card>, int?)> FromServerAsync(int offset, CancellationToken cancel)
    {
        var cards = new List<Card>();
        int? at = offset;
        var pages = 0;
        while (at is { } start)
        {
            var page = await signedIn.Api.Items.GetAsync(q =>
            {
                q.QueryParameters.Kind = ItemKind;
                q.QueryParameters.Sort = Sort == LibrarySort.Title ? ItemSort.Title : ItemSort.Added;
                q.QueryParameters.GenreId = GenreId;
                q.QueryParameters.KidsContent = KidsOnly ? true : null;
                q.QueryParameters.Limit = PageSize;
                q.QueryParameters.Offset = start;
            }, cancel);
            var items = (page?.Items ?? []).Where(i => i.Id is not null).ToList();
            var marks = await reader.ReadAsync(items, cancel);
            cards.AddRange(items.Where(i => Keeps(i, marks)).Select(i => Cards.Item(i, marks)).OfType<Card>());
            at = page?.NextOffset is { } n && n > start ? n : null;
            pages++;
            // A filter the server cannot apply thins a page: read on until the grid has enough to show.
            if (cards.Count >= PageSize || pages >= 5 && cards.Count > 0) break;
        }
        return (cards, at);
    }

    private async Task<(IReadOnlyList<Card>, int?)> FromMemoryAsync(int offset, CancellationToken cancel)
    {
        arranged = offset == 0 || arranged is null ? await ArrangeAsync(cancel) : arranged;
        var slice = arranged.Skip(offset).Take(PageSize).ToList();
        var marks = everything ?? await reader.ReadAsync(slice, cancel);
        var next = offset + PageSize < arranged.Count ? offset + PageSize : (int?)null;
        return (slice.Select(i => Cards.Item(i, marks)).OfType<Card>().ToList(), next);
    }

    private async Task<List<Item>> ArrangeAsync(CancellationToken cancel)
    {
        var items = FavoritesOnly ? await FavoriteItemsAsync(cancel) : await AllItemsAsync(cancel);
        if (Unwatched || Sort == LibrarySort.LastWatched) everything = await reader.ReadAsync(items, cancel, everything: true);
        var marks = everything ?? [];
        var kept = items.Where(i => Keeps(i, marks) && (GenreId is not { } genre || !FavoritesOnly || i.Genres?.Any(g => g.Id == genre) == true)).ToList();
        return Arrange(kept, marks);
    }

    private async Task<List<Item>> AllItemsAsync(CancellationToken cancel) =>
        (await Pages.AllAsync<Item>(async offset =>
        {
            var page = await signedIn.Api.Items.GetAsync(q =>
            {
                q.QueryParameters.Kind = ItemKind;
                q.QueryParameters.GenreId = GenreId;
                q.QueryParameters.KidsContent = KidsOnly ? true : null;
                q.QueryParameters.Limit = 200;
                q.QueryParameters.Offset = offset;
            }, cancel);
            return (page?.Items, page?.NextOffset);
        }, cancel)).Where(i => i.Id is not null).ToList();

    private async Task<List<Item>> FavoriteItemsAsync(CancellationToken cancel)
    {
        var favorites = await Pages.AllAsync<Favorite>(async offset =>
        {
            var page = await signedIn.Api.Profiles[signedIn.ProfileId].Favorites.GetAsync(q =>
            {
                q.QueryParameters.Kind = tv ? FavoriteKind.Show : FavoriteKind.Movie;
                q.QueryParameters.Limit = 200;
                q.QueryParameters.Offset = offset;
            }, cancel);
            return (page?.Items, page?.NextOffset);
        }, cancel);
        var found = new List<Item>();
        foreach (var chunk in favorites.Where(f => f.ItemId is not null).Select(f => f.ItemId!.Value).Chunk(8))
            found.AddRange((await Task.WhenAll(chunk.Select(id => ItemOrNullAsync(id, cancel)))).OfType<Item>());
        return found.Where(i => i.Kind == ItemKind && i.Id is not null && (!KidsOnly || i.ShownAudience == Audience.Kids)).ToList();
    }

    private async Task<Item?> ItemOrNullAsync(Guid id, CancellationToken cancel)
    {
        try
        {
            return await signedIn.Api.Items[id].GetAsync(cancellationToken: cancel);
        }
        catch (ApiFailure f) when (f.NotFound)
        {
            return null;
        }
    }

    /// <summary>Whether a title passes the filters the server did not apply.</summary>
    private bool Keeps(Item item, IReadOnlyDictionary<Guid, Mark> marks) =>
        (!Unwatched || marks.GetValueOrDefault(item.Id!.Value) is { Unwatched: > 0 })
        && (For is not { } who || item.ShownAudience == who);

    private List<Item> Arrange(List<Item> items, IReadOnlyDictionary<Guid, Mark> marks)
    {
        DateTimeOffset? Played(Item i) => marks.GetValueOrDefault(i.Id!.Value)?.LastPlayed;
        var name = StringComparer.InvariantCultureIgnoreCase;
        bool Lacks(Item i) => Sort switch
        {
            LibrarySort.Released => Titles.Year(i) is null,
            LibrarySort.LastWatched => Played(i) is null,
            _ => false,
        };

        // The sort's forward order, whole: ties fall to when a title was added, then its id.
        int Forward(Item a, Item b)
        {
            var order = Sort switch
            {
                LibrarySort.Title => name.Compare(a.SortTitle ?? Titles.Title(a), b.SortTitle ?? Titles.Title(b)),
                LibrarySort.Released => Nullable.Compare(Titles.Year(b), Titles.Year(a)),
                LibrarySort.LastWatched => Nullable.Compare(Played(b), Played(a)),
                _ => 0,
            };
            if (order != 0) return order;
            if (Sort != LibrarySort.Title) order = Nullable.Compare(b.AddedAt, a.AddedAt);
            return order != 0 ? order : a.Id!.Value.CompareTo(b.Id!.Value);
        }

        return items.Order(Comparer<Item>.Create((a, b) =>
        {
            if (Lacks(a) != Lacks(b)) return Lacks(a) ? 1 : -1;
            return Reversed ? Forward(b, a) : Forward(a, b);
        })).ToList();
    }
}
