using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

public enum LibrarySort { RecentlyAdded, Title, Released, LastWatched }

/// <summary>One entry of the sort menu; <see cref="Selected"/> marks the current one.</summary>
public sealed record SortChoice(LibrarySort Sort, string Title, bool Selected)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Title;
}

public sealed record GenreChoice(Guid Id, string Name);

/// <summary>One entry of the For pick: Anyone (null) or who a title is for.</summary>
public sealed record AudienceChoice(Audience? Audience, string Name);

/// <summary>The filters a Library of one kind keeps for its profile until sign-out: Unwatched, Favorites, genre and For.</summary>
internal sealed record LibraryFilters(bool Unwatched, bool FavoritesOnly, Guid? GenreId, Audience? For);

/// <summary>
/// The titles of every library of one kind (Movies or TV) the profile browses, read whole from the
/// replica and filtered, sorted and counted in memory, then shown a page at a time as they are
/// scrolled. The catalog reads again on a library or household change; a watch change re-reads the
/// marks of the titles it names, or, while the list is ordered or filtered by watching, the whole
/// list at most once a minute unless it names a title of it.
/// </summary>
public sealed partial class LibraryViewModel : PagedViewModel
{
    private static readonly List<AudienceChoice> Audiences =
    [
        new(null, "Anyone"), new(Api.Models.Audience.Adults, "Adults"), new(Api.Models.Audience.Everyone, "Everyone"), new(Api.Models.Audience.Kids, "Kids"),
    ];

    private static readonly ConditionalWeakTable<SignedIn, Dictionary<bool, LibraryFilters>> Kept = [];

    private readonly SignedIn signedIn;
    private readonly ProfileValues values;
    private readonly bool tv;
    private readonly bool ready;
    private readonly WatchPacer pacer;
    private List<Item> titles = [];
    private HashSet<Guid> apart = [];
    private Dictionary<Guid, Mark> marks = [];
    private HashSet<Guid> favorites = [];
    private List<Item> arranged = [];

    public LibraryViewModel(SignedIn signedIn, LibraryRoute route)
    {
        this.signedIn = signedIn;
        values = new ProfileValues(signedIn);
        pacer = new WatchPacer(signedIn.Time, Changed);
        tv = route.Kind == LibraryKind.Tv;
        Selection = new(signedIn);
        Selection.Use(tv ? SelectKind.Show : SelectKind.Movie, SelectionSource.Of(this));
        Title = tv ? "TV" : "Movies";
        OffersAudience = signedIn.Profile.Kind == AccountKind.Adult;
        Sort = StoredSort() ?? LibrarySort.RecentlyAdded;
        Reversed = StoredSort() is not null && values.Get(Key(".reversed")) == "true";
        if (Kept.GetOrCreateValue(signedIn).GetValueOrDefault(tv) is { } kept)
            (Unwatched, FavoritesOnly, GenreId, For) = (kept.Unwatched, kept.FavoritesOnly, kept.GenreId, kept.For);
        Views = new KindViews(signedIn, tv ? PlaylistKind.Tv : PlaylistKind.Movies, !tv);
        Views.PropertyChanged += (sender, e) =>
        {
            if (e.PropertyName == nameof(KindViews.Current) && Views.Current is not null) Selection.End();
        };
        ready = true;
        var replica = signedIn.Sync.Replica;
        FollowReplica(replica, ReplicaGroup.Library);
        FollowReplica(replica, ReplicaGroup.Household);
        FollowReplica(replica, ReplicaGroup.Favorites, _ => FavoritesOnly);
        Follow(replica.OnChange(c =>
        {
            if (c.Group != ReplicaGroup.Watched) return;
            if (c.Ids is not { } ids) Changed();
            else _ = WatchedAsync(ids);
        }));
        if (signedIn.Downloads is { } downloads)
            Follow(downloads.OnFilterChanged(() =>
            {
                OnPropertyChanged(nameof(DownloadedOnly));
                OnPropertyChanged(nameof(EmptyText));
                FilterChanged();
            }));
    }

    /// <summary>"Movies" or "TV".</summary>
    public string Title { get; }

    /// <summary>The first tab, the library's titles: "Movies" or "Shows".</summary>
    public string TitlesTab => tv ? "Shows" : "Movies";

    public LibrarySelection Selection { get; }

    /// <summary>What to say under the filters while <see cref="Items"/> is empty and the first page has come: "No movies match."</summary>
    public string EmptyText => DownloadedOnly ? "Nothing downloaded here yet." : tv ? "No shows match." : "No movies match.";

    public bool OffersDownloaded => signedIn.Downloads is not null;

    /// <summary>Only what plays from this device; one switch for every list, which going offline turns on.</summary>
    public bool DownloadedOnly
    {
        get => signedIn.Downloads?.DownloadedOnly == true;
        set
        {
            if (signedIn.Downloads is { } downloads && value != DownloadedOnly) downloads.DownloadedOnly = value;
        }
    }

    /// <summary>Whether a view of the movie collections is offered: collections group movies, not shows.</summary>
    public bool OffersCollections => !tv;

    /// <summary>The Collections, Playlists and Stations views beside the titles.</summary>
    public KindViews Views { get; }

    /// <summary>Whether the For pick is offered: the active profile is an adult.</summary>
    public bool OffersAudience { get; }

    public IReadOnlyList<AudienceChoice> AudienceChoices => Audiences;

    /// <summary>The Sort picker's label: "Sort: Recently added".</summary>
    public string SortLabel => $"Sort: {SortTitle(Sort)}";

    public IReadOnlyList<SortChoice> Sorts => Offering.Select(s => new SortChoice(s, SortTitle(s), s == Sort)).ToList();

    /// <summary>The genres of these titles, by name, for the Genre pick (its "Any genre" is GenreId null).</summary>
    public ObservableCollection<GenreChoice> Genres { get; } = [];

    public string AnyGenre => "Any genre";

    /// <summary>The Genre tag: "Genre", or "Genre: Comedy" once one is picked.</summary>
    public string GenreLabel => Genres.FirstOrDefault(g => g.Id == GenreId) is { } genre ? $"Genre: {genre.Name}" : "Genre";

    /// <summary>The For tag: "For", or "For: Kids" once one is picked.</summary>
    public string ForLabel => For is { } who ? $"For: {Audiences.First(a => a.Audience == who).Name}" : "For";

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

    /// <summary>How many titles show of how many of the kind: "412 movies", or "38 of 412 movies" while a filter is on; empty before the first read.</summary>
    [ObservableProperty]
    public partial string CountText { get; private set; } = "";

    /// <summary>How many filters are on, as the Filter button's badge counts them.</summary>
    public int FilterCount => (Unwatched ? 1 : 0) + (FavoritesOnly ? 1 : 0) + (GenreId is null ? 0 : 1) + (For is null ? 0 : 1) + (DownloadedOnly ? 1 : 0);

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
                DownloadedOnly ? "Downloaded" : null,
            };
            return parts.Any(p => p is not null) ? Words.Join([.. parts]) : "None";
        }
    }

    /// <summary>The list is ordered or filtered by watching, so watching anywhere may move it.</summary>
    private bool FollowsWatching => Unwatched || Sort == LibrarySort.LastWatched;

    private static IReadOnlyList<LibrarySort> Offering => [LibrarySort.RecentlyAdded, LibrarySort.Title, LibrarySort.Released, LibrarySort.LastWatched];

    public override Task AppearAsync() => Task.WhenAll(base.AppearAsync(), Views.AppearAsync());

    public override void Disappear()
    {
        Selection.End();
        base.Disappear();
        Views.Disappear();
    }

    public override void Dispose()
    {
        Views.Dispose();
        base.Dispose();
    }

    /// <summary>The current sort flips its direction; another starts in its own default one.</summary>
    [RelayCommand]
    private void ChooseSort(LibrarySort sort) => Arrange(sort, sort == Sort && !Reversed);

    /// <summary>The Sort picker: another sort starts in its default direction; the current one stays as it is.</summary>
    [RelayCommand]
    private void SetSort(LibrarySort sort)
    {
        if (sort != Sort) Arrange(sort, false);
    }

    /// <summary>The Reverse order toggle: the current sort against its default direction, or back.</summary>
    [RelayCommand]
    private void SetReversed(bool reversed)
    {
        if (reversed != Reversed) Arrange(Sort, reversed);
    }

    [RelayCommand]
    private void ClearFilters()
    {
        (Unwatched, FavoritesOnly, GenreId, For) = (false, false, null, null);
        DownloadedOnly = false;
    }

    partial void OnUnwatchedChanged(bool value) => FilterChanged();

    partial void OnFavoritesOnlyChanged(bool value) => FilterChanged();

    partial void OnGenreIdChanged(Guid? value) => FilterChanged();

    partial void OnForChanged(Audience? value) => FilterChanged();

    private void Arrange(LibrarySort sort, bool reversed)
    {
        (Sort, Reversed) = (sort, reversed);
        values.Set(Key(""), char.ToLowerInvariant(sort.ToString()[0]) + sort.ToString()[1..]);
        values.Set(Key(".reversed"), reversed ? "true" : null);
        OnPropertyChanged(nameof(Sorts));
        OnPropertyChanged(nameof(SortLabel));
        Rearrange();
    }

    private void FilterChanged()
    {
        OnPropertyChanged(nameof(FilterCount));
        OnPropertyChanged(nameof(FilterSummary));
        OnPropertyChanged(nameof(GenreLabel));
        OnPropertyChanged(nameof(ForLabel));
        if (!ready) return;
        Kept.GetOrCreateValue(signedIn)[tv] = new LibraryFilters(Unwatched, FavoritesOnly, GenreId, For);
        Rearrange();
    }

    /// <summary>Arranges again what was read, from the first page; before the first read there is nothing to arrange.</summary>
    private void Rearrange()
    {
        if (pacer.ReadAt == default) return;
        arranged = Arranged();
        Restart();
    }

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

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        var (read, held, all, stars) = await signedIn.Sync.Replica.ReadAsync(db =>
        {
            var (browsed, kids) = CatalogRows.Titles(db, profile, ItemKind);
            return (browsed, kids, ReplicaMarks.Read(db, profile, [.. browsed, .. kids], everything: true), CatalogRows.Favorites(db, profile));
        });
        cancel.ThrowIfCancellationRequested();
        (titles, apart, marks, favorites) = ([.. read, .. held], held.Select(i => i.Id!.Value).ToHashSet(), all, stars);
        pacer.Read();
        // A genre no title carries any longer is dropped.
        Genres.Patch(read.SelectMany(i => i.Genres ?? []).Where(g => g.Id is not null && !string.IsNullOrEmpty(g.Name))
            .DistinctBy(g => g.Id).Select(g => new GenreChoice(g.Id!.Value, g.Name!))
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), g => g.Id);
        if (GenreId is { } genre && Genres.All(g => g.Id != genre)) GenreId = null;
        OnPropertyChanged(nameof(FilterSummary));
        OnPropertyChanged(nameof(GenreLabel));
        arranged = Arranged();
        await base.LoadAsync(cancel);
    }

    protected override Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel)
    {
        var slice = arranged.Skip(offset).Take(PageSize).ToList();
        var next = offset + PageSize < arranged.Count ? offset + PageSize : (int?)null;
        return Task.FromResult<(IReadOnlyList<Card>, int?)>((slice.Select(i => Cards.Item(i, marks)).OfType<Card>().ToList(), next));
    }

    /// <summary>
    /// A watch change naming ids, an episode naming its show: while watching orders or filters the
    /// list, it reads again now if it names a title the list shows, else once the pace allows;
    /// otherwise the marks of the titles it names are read again in place.
    /// </summary>
    private async Task WatchedAsync(IReadOnlySet<Guid> ids)
    {
        var all = titles.Select(i => i.Id!.Value).ToHashSet();
        var named = (await signedIn.Sync.Replica.ReadAsync(db => ReplicaMarks.Moved(db, ids))).Where(all.Contains).ToHashSet();
        if (FollowsWatching)
        {
            if (arranged.Any(i => named.Contains(i.Id!.Value))) Changed();
            else await pacer.HeardAsync();
            return;
        }
        if (named.Count == 0) return;
        if (!IsShown)
        {
            Changed();
            return;
        }
        var profile = signedIn.ProfileId;
        var items = titles.Where(i => named.Contains(i.Id!.Value)).ToList();
        foreach (var (id, mark) in await signedIn.Sync.Replica.ReadAsync(db => ReplicaMarks.Read(db, profile, items))) marks[id] = mark;
        foreach (var item in items)
        {
            var at = Items.ToList().FindIndex(c => c.Key == item.Id!.Value.ToString());
            if (at >= 0 && Cards.Item(item, marks) is { } card) Items[at] = card;
        }
    }

    /// <summary>The titles passing the filters, in the sort's order, and the count beside them.</summary>
    private List<Item> Arranged()
    {
        var kind = titles.Where(i => For == Audience.Kids || !apart.Contains(i.Id!.Value)).ToList();
        var downloaded = signedIn.Downloads?.Kept();
        var kept = kind.Where(i =>
            (downloaded is null || downloaded.Contains(i.Id!.Value))
            && (!Unwatched || marks.GetValueOrDefault(i.Id!.Value) is { Unwatched: > 0 })
            && (!FavoritesOnly || favorites.Contains(i.Id!.Value))
            && (GenreId is not { } genre || i.Genres?.Any(g => g.Id == genre) == true)
            && (For is not { } who || i.ShownAudience == who)).ToList();
        var noun = tv ? "show" : "movie";
        CountText = FilterCount == 0 ? Words.Count(kind.Count, noun) : $"{kept.Count} of {Words.Count(kind.Count, noun)}";
        return Sorted(kept);
    }

    private List<Item> Sorted(List<Item> items)
    {
        DateTimeOffset? Played(Item i) => marks.GetValueOrDefault(i.Id!.Value)?.LastPlayed;
        var culture = CultureInfo.CurrentCulture.CompareInfo;
        bool Lacks(Item i) => Sort switch
        {
            LibrarySort.Released => Titles.Year(i) is null,
            LibrarySort.LastWatched => Played(i) is null,
            _ => false,
        };

        // The sort's forward order, whole: a title's ties fall to its id; any other's to when the title was added, then its id, latest first.
        int Forward(Item a, Item b)
        {
            if (Sort == LibrarySort.Title)
            {
                var order = culture.Compare(a.SortTitle ?? Titles.Title(a), b.SortTitle ?? Titles.Title(b),
                    CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.NumericOrdering);
                return order != 0 ? order : a.Id!.Value.CompareTo(b.Id!.Value);
            }
            var key = Sort switch
            {
                LibrarySort.Released => Nullable.Compare(Titles.Year(b), Titles.Year(a)),
                LibrarySort.LastWatched => Nullable.Compare(Played(b), Played(a)),
                _ => 0,
            };
            if (key != 0) return key;
            key = Nullable.Compare(b.AddedAt, a.AddedAt);
            return key != 0 ? key : b.Id!.Value.CompareTo(a.Id!.Value);
        }

        return items.Order(Comparer<Item>.Create((a, b) =>
        {
            if (Lacks(a) != Lacks(b)) return Lacks(a) ? 1 : -1;
            return Reversed ? Forward(b, a) : Forward(a, b);
        })).ToList();
    }
}
