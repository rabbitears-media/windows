using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>What an item's page is of.</summary>
public enum DetailKind { Movie, Show, Season, Episode }

/// <summary>Words that open a page: a season's or episode's show and season, or a collection a movie is in. <see cref="Lead"/> separates a link from the one before it.</summary>
public sealed record DetailLink(string Text, Route Route)
{
    public string Lead { get; init; } = "";
}

/// <summary>One edition of a movie to pick from; <see cref="Line"/> is its length and best quality.</summary>
public sealed record EditionChoice(Guid Id, string Name, string? Line)
{
    /// <summary>"Extended · 3h 48m · 4K, 1080p": what a picker names it, the name, the length and every copy's quality.</summary>
    public string Label { get; init; } = Name;

    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Name, Line]);
}

/// <summary>One audio track of the file Play starts; <see cref="Label"/> is "English · 5.1".</summary>
public sealed record AudioChoice(Guid Id, string Label)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Label;
}

/// <summary>
/// One episode of a season, as its list draws it; <see cref="Play"/> is what choosing Play on it starts.
/// <see cref="ListTitle"/> is its list's own heading ("3. The Title"), <see cref="Current"/> whether Play on the season starts it.
/// </summary>
public sealed record EpisodeRow(
    Guid Id,
    string Code,
    string Title,
    string? Overview,
    string Line,
    string? Artwork,
    int WatchStep,
    bool Unavailable,
    Route Route,
    PlayRequest Play,
    string ListTitle = "",
    bool Current = false)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Title, Line]);
}

/// <summary>A film or episode next to this one, its <see cref="Heading"/> "Next episode" or "Previous film".</summary>
public sealed record NeighborRow(string Heading, EpisodeRow Row);

/// <summary>Who a title is for, as the For menu offers it; null is By rating (the mark cleared).</summary>
public sealed record ForChoice(Audience? Audience, string Name)
{
    /// <summary>A movie's or show's: a mark, or By rating.</summary>
    public static IReadOnlyList<ForChoice> Titles { get; } =
        [new(Api.Models.Audience.Adults, "Adults"), new(Api.Models.Audience.Everyone, "Everyone"), new(Api.Models.Audience.Kids, "Kids"), new(null, "By rating")];

    /// <summary>A channel's, which has no rating to go by: unmarked, it is for adults.</summary>
    public static IReadOnlyList<ForChoice> Channels { get; } = [.. Titles.Take(3)];
}

/// <summary>
/// A movie, show, season or episode: <see cref="Kind"/> says which, and each part of the page that
/// does not apply to it is empty (<see cref="Seasons"/> of a show, <see cref="Episodes"/> of a season).
/// It reads the replica. A watch change to what the page shows reads only the watching again, in place;
/// a library or household change reads the page again, and a star change the star.
/// </summary>
public sealed partial class ItemViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private readonly Guid id;
    private readonly object gate = new();
    private HashSet<Guid> watching = [];
    private Item? item;
    private Item? holder;
    private WatchState? state;
    private Item? targetItem;
    private WatchState? targetState;
    private ShowProgress? progress;
    private PlayButton? button;
    private bool marksWatched = true;
    private PlayRequest? play;
    private PlayRequest? startOver;
    private List<Item> children = [];
    private List<MediaFile> files = [];
    private Guid? audioPick;
    private Guid? defaultEdition;
    private bool showingAudio;
    private MediaFile? shownFile;
    private Verdict? verdict;
    private bool asking;
    private Func<Task<CapabilitySnapshot>>? snapshot;
    private string facts = "";
    private string headFacts = "";
    private bool loaded;
    private int echoes;

    public ItemViewModel(SignedIn signedIn, ItemRoute route)
    {
        this.signedIn = signedIn;
        id = route.ItemId;
        var replica = signedIn.Sync.Replica;
        FollowReplica(replica, ReplicaGroup.Library, c => !Echoed(c));
        FollowReplica(replica, ReplicaGroup.Household);
        Follow(replica.OnChange(c =>
        {
            if (c.Group == ReplicaGroup.Watched) _ = WatchedAsync(c);
            else if (c.Group == ReplicaGroup.Progress) _ = RunAsync(c);
            else if (c.Group == ReplicaGroup.Favorites && c.Names("favorite", new RowKey(signedIn.ProfileId, id))) _ = StarAsync();
        }));
        Follow(signedIn.OnReach(() =>
        {
            PlaysChanged();
            _ = PlayabilityAsync();
        }));
    }

    /// <summary>The capabilities this device plays with, as the player sends them: set before the page shows, as the player's are. Without it no playability is asked.</summary>
    public void Attach(Func<Task<CapabilitySnapshot>> snapshot) => this.snapshot = snapshot;

    /// <summary>The item's id, as Add to playlist takes it.</summary>
    public Guid ItemId => id;

    [ObservableProperty]
    public partial DetailKind Kind { get; private set; }

    /// <summary>The page's heading: a movie's or show's title, a season's "Season 2", an episode's own title (its code for an untitled one).</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>What the page's heading says: a movie's or show's "Title (2024)", a season's "Season 2 (2022)", an episode's "5. Title".</summary>
    [ObservableProperty]
    public partial string HeadingTitle { get; private set; } = "";

    /// <summary>The show's, or a movie's own, content rating, drawn beside the heading; null for none.</summary>
    [ObservableProperty]
    public partial string? Rating { get; private set; }

    /// <summary>"1h 54m · Drama · 1h 12m left": the facts under the heading, with the time left while what Play starts is in progress.</summary>
    [ObservableProperty]
    public partial string Facts { get; private set; } = "";

    /// <summary>A line above the heading: a season's show, an episode's "Show · S1 E5"; null for a movie or show.</summary>
    [ObservableProperty]
    public partial string? Eyebrow { get; private set; }

    /// <summary>A season's show, an episode's show and season, each opening its page; empty for a movie or show.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DetailLink> EyebrowLinks { get; private set; } = [];

    /// <summary>"1h 54m · 2024 · PG-13 · Drama · 1h 12m left": the facts under the heading, with the time left while what Play starts is in progress.</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = "";

    [ObservableProperty]
    public partial string? Overview { get; private set; }

    [ObservableProperty]
    public partial string? Poster { get; private set; }

    [ObservableProperty]
    public partial string? Backdrop { get; private set; }

    /// <summary>How far into a movie or episode its saved place is, 0 to 100, while Play resumes it; else 0.</summary>
    [ObservableProperty]
    public partial double ResumePercent { get; private set; }

    /// <summary>0 to 100 as <see cref="WatchSteps"/> counts it, of this title or of everything in this show or season.</summary>
    [ObservableProperty]
    public partial int WatchStep { get; private set; }

    /// <summary>"Mark as Watched" or "Mark as Unwatched": the opposite of the mark, but an item with a resume position always offers Mark as Watched.</summary>
    public string WatchedLabel => marksWatched ? "Mark as Watched" : "Mark as Unwatched";

    [ObservableProperty]
    public partial bool IsFavorite { get; private set; }

    public string FavoriteLabel => IsFavorite ? "Unfavorite" : "Favorite";

    /// <summary>A movie or episode with no file on disk; Play is off for it.</summary>
    [ObservableProperty]
    public partial bool IsUnavailable { get; private set; }

    /// <summary>Why the last action failed; null after one that works.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    // Playing.

    [ObservableProperty]
    public partial bool CanPlay { get; private set; }

    /// <summary>
    /// "Resume" while what Play starts has a saved place, else "Play"; a show's or season's, on a server with show-runs,
    /// "Start", "Continue" or "Rewatch".
    /// </summary>
    [ObservableProperty]
    public partial string PlayLabel { get; private set; } = "Play";

    /// <summary>What Play starts: "S2 E4 · Woe’s Hollow" for an episode, "S2 E4 · Woe’s Hollow · 23m left" for a show's or season's in progress; "" for a movie.</summary>
    [ObservableProperty]
    public partial string PlayLine { get; private set; } = "";

    /// <summary>Whether the page has a Play: a movie or episode always, a show or season while it has an episode to play.</summary>
    [ObservableProperty]
    public partial bool HasPlay { get; private set; }

    /// <summary>What a show's or season's Play starts, "S2 E4 · Woe’s Hollow"; "" for a movie or episode.</summary>
    [ObservableProperty]
    public partial string PlaySpan { get; private set; } = "";

    /// <summary>Play, Resume and Start over can start now: off while what they play needs a server that doesn't answer.</summary>
    public bool PlaysNow => play is not { } request || signedIn.Plays(request.ItemId);

    /// <summary>Whether Start over is offered: what Play starts is in progress.</summary>
    [ObservableProperty]
    public partial bool CanStartOver { get; private set; }

    /// <summary>Whether Dismiss is offered: a movie or episode with a saved place, a show or season whose run is active.</summary>
    [ObservableProperty]
    public partial bool CanDismiss { get; private set; }

    /// <summary>Whether Shuffle is offered: a show or season with an episode to play.</summary>
    [ObservableProperty]
    public partial bool CanShuffle { get; private set; }

    /// <summary>A show's or season's episode Play starts: the one in progress, else the next to watch.</summary>
    [ObservableProperty]
    public partial EpisodeRow? NextUp { get; private set; }

    // The details block.

    /// <summary>The collections a movie is in, each opening its page; empty for anything else.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DetailLink> CollectionLinks { get; private set; } = new List<DetailLink>();

    /// <summary>An episode's first three cast names, "Ana Reyes, Bo Lin"; "" for anything else.</summary>
    [ObservableProperty]
    public partial string GuestStars { get; private set; } = "";

    /// <summary>"1080p · HDR10 · English · 5.1 · English, French": what the file Play starts plays as; "" for a show or season.</summary>
    [ObservableProperty]
    public partial string FormatLine { get; private set; } = "";

    /// <summary>The parts of <see cref="FormatLine"/>, each with its glyph.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<FormatPart> FormatParts { get; private set; } = [];

    /// <summary>"Direct play on this device", or how the server converts, as it last said; "" until it does, and while offline.</summary>
    [ObservableProperty]
    public partial string PlayabilityLine { get; private set; } = "";

    /// <summary>Whether the server plays it as is, which its line says in green rather than gold.</summary>
    [ObservableProperty]
    public partial bool PlayabilityDirect { get; private set; }

    /// <summary>Audio (the track Play starts), Subtitles, Video and File (none for an episode) of the file Play starts.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DetailRow> Details { get; private set; } = [];

    /// <summary>What a TV lists under the overview: an episode's Guest stars, then <see cref="Details"/> with the playability ending the Video line.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DetailRow> TvDetails { get; private set; } = new List<DetailRow>();

    // Editions.

    public ObservableCollection<EditionChoice> Editions { get; } = [];

    /// <summary>The edition Play starts; a pick of <see cref="Editions"/>. Null for a title with one.</summary>
    [ObservableProperty]
    public partial EditionChoice? SelectedEdition { get; set; }

    public bool HasEditions => Editions.Count > 1;

    // Audio.

    /// <summary>The audio tracks of the file Play starts (the chosen edition's first copy, else the item's first file); empty with fewer than two.</summary>
    public ObservableCollection<AudioChoice> AudioTracks { get; } = [];

    /// <summary>The track Audio shows: the pick, else the file's default. Setting it picks the track Play and Start over send.</summary>
    [ObservableProperty]
    public partial AudioChoice? SelectedAudio { get; set; }

    /// <summary>Whether Audio is offered: a movie's or episode's file with more than one audio track.</summary>
    public bool HasAudioChoices => AudioTracks.Count > 1;

    // Contents.

    public ObservableCollection<Card> Seasons { get; } = [];

    public ObservableCollection<EpisodeRow> Episodes { get; } = [];

    public ObservableCollection<Card> Cast { get; } = [];

    /// <summary>Directors, writers and the like; a person who has several jobs shows once with all of them.</summary>
    public ObservableCollection<Card> Crew { get; } = [];

    /// <summary>The movie's collections, each with its other films; See all opens the collection.</summary>
    public ObservableCollection<HomeShelf> RelatedShelves { get; } = [];

    /// <summary>The occasions in season that include this title, each with some of its other members; See all opens the occasion.</summary>
    public ObservableCollection<HomeShelf> OccasionShelves { get; } = [];

    /// <summary>A movie's or episode's neighbors as rows, Next before Previous, each only when there is one.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<NeighborRow> Neighbors { get; private set; } = [];

    /// <summary>A movie's or episode's neighbors, as its Previous and Next film or episode.</summary>
    [ObservableProperty]
    public partial Card? Previous { get; private set; }

    [ObservableProperty]
    public partial Card? Next { get; private set; }

    public string PreviousLabel => Kind == DetailKind.Episode ? "Previous episode" : "Previous film";

    public string NextLabel => Kind == DetailKind.Episode ? "Next episode" : "Next film";

    // Going elsewhere, and For.

    public bool CanGoToShow => Kind is DetailKind.Season or DetailKind.Episode && item?.ShowId is not null;

    public bool CanGoToSeason => Kind == DetailKind.Episode && item?.ParentId is not null;

    /// <summary>Whether For is offered: an adult profile, where the movie or the show of a season or episode is in hand to mark.</summary>
    public bool CanSetFor => holder is not null && signedIn.Profile.Kind == AccountKind.Adult;

    public IReadOnlyList<ForChoice> ForOptions => ForChoice.Titles;

    /// <summary>The mark an adult set on the movie, or on the show of a season or episode; null when the rating decides.</summary>
    [ObservableProperty]
    public partial Audience? ForSetting { get; private set; }

    /// <summary>Who the movie, or the show of a season or episode, is for as shown: "Adults", "Everyone" or "Kids".</summary>
    [ObservableProperty]
    public partial string? ForName { get; private set; }

    /// <summary>The audio pick a Watch Together start carries: none while another edition than the default is chosen, as the shared start plays the default.</summary>
    public Guid? TogetherAudioTrackId => SelectedEdition is { } e && e.Id != defaultEdition ? null : audioPick;

    partial void OnSelectedEditionChanged(EditionChoice? value)
    {
        if (!loaded) return;
        // A pick names a track of one edition's file.
        audioPick = null;
        ShowAudio();
        Refresh();
    }

    partial void OnSelectedAudioChanged(AudioChoice? value)
    {
        if (showingAudio) return;
        audioPick = value?.Id;
        ShowDetails();
        Refresh();
    }

    partial void OnWatchStepChanged(int value) => OnPropertyChanged(nameof(WatchedLabel));

    private bool Runs => signedIn.Features.Has(ServerFeatures.ShowRuns);

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteLabel));

    [RelayCommand(CanExecute = nameof(PlaysNow))]
    private void Play()
    {
        if (play is { } request && PlaysNow) signedIn.Navigator.Go(new PlayerRoute(request));
    }

    [RelayCommand(CanExecute = nameof(PlaysNow))]
    private void StartOver()
    {
        if (startOver is { } request && PlaysNow) signedIn.Navigator.Go(new PlayerRoute(request));
    }

    [RelayCommand]
    private void PlayEpisode(EpisodeRow row)
    {
        if (signedIn.Plays(row.Id)) signedIn.Navigator.Go(new PlayerRoute(row.Play));
    }

    private void PlaysChanged()
    {
        OnPropertyChanged(nameof(PlaysNow));
        PlayCommand.NotifyCanExecuteChanged();
        StartOverCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Plays every episode with a file in a fresh random order, from the start of each; offline, only those on the device.</summary>
    [RelayCommand]
    private async Task ShuffleAsync()
    {
        try
        {
            var profile = signedIn.ProfileId;
            var playable = Kind == DetailKind.Show
                ? await signedIn.Sync.Replica.ReadAsync(db => DetailRows.PlayableEpisodes(db, profile, id))
                : children.Where(e => e.Unavailable != true && e.Id is not null).Select(e => e.Id!.Value).ToList();
            var order = Shuffling.Order(playable.Where(signedIn.Plays).ToList(), Random.Shared);
            if (order.Count == 0) return;
            signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(order[0]) { PositionMs = 0, Queue = order.Skip(1).ToList() }));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Notice = Said(e);
        }
    }

    /// <summary>The screen follows the watch change the write makes, which reads its marks again.</summary>
    [RelayCommand]
    private Task ToggleWatchedAsync() =>
        WriteAsync(() =>
        {
            var watched = marksWatched;
            var queue = signedIn.Sync.Queue;
            return Kind is DetailKind.Movie or DetailKind.Episode
                ? queue.PutWatchStateAsync(watched, id, signedIn.ProfileId)
                : queue.PutWatchStatesAsync(watched, [id], signedIn.ProfileId);
        });

    [RelayCommand]
    private Task ToggleFavoriteAsync() =>
        WriteAsync(() => IsFavorite
            ? signedIn.Sync.Queue.DeleteFavoriteAsync(id, signedIn.ProfileId)
            : signedIn.Sync.Queue.PutFavoriteAsync(id, signedIn.ProfileId));

    /// <summary>Takes a movie or episode out of Continue watching, keeping whether it was watched; ends a show's or season's run, and with it the resume position of the episode it is at.</summary>
    [RelayCommand]
    private Task DismissAsync() => WriteAsync(() => Kind is DetailKind.Show or DetailKind.Season
        ? signedIn.Sync.Queue.DeleteShowRunAsync(signedIn.ProfileId, ShowId)
        : signedIn.Sync.Queue.DismissWatchStateAsync(id, signedIn.ProfileId));

    private Guid ShowId => Kind == DetailKind.Show ? id : item?.ShowId ?? id;

    /// <summary>
    /// Marks the movie, or the show of a season or episode. The write's own library change is
    /// held back, so the page shows the mark from the replica rather than reading itself again.
    /// </summary>
    [RelayCommand]
    private async Task SetForAsync(ForChoice choice)
    {
        if (holder?.Id is not { } target) return;
        lock (gate) echoes++;
        try
        {
            await signedIn.Sync.Queue.SetAudienceAsync(choice.Audience, target, signedIn.ProfileId);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            lock (gate) echoes--;
            Notice = Said(e);
            return;
        }
        Notice = null;
        var profile = signedIn.ProfileId;
        ShowFor(await signedIn.Sync.Replica.ReadAsync(db => ReplicaRows.ItemsByIds(db, profile, [target]).FirstOrDefault()));
    }

    /// <summary>Opens a previous or next film or episode in place of this page, so Back skips this one.</summary>
    [RelayCommand]
    private void ReplaceWith(Card card) => signedIn.Navigator.Replace(card.Route);

    [RelayCommand]
    private void ReplaceWithRow(EpisodeRow row) => signedIn.Navigator.Replace(row.Route);

    [RelayCommand]
    private void GoToShow()
    {
        if (CanGoToShow) signedIn.Navigator.Go(new ItemRoute(item!.ShowId!.Value));
    }

    [RelayCommand]
    private void GoToSeason()
    {
        if (CanGoToSeason) signedIn.Navigator.Go(new ItemRoute(item!.ParentId!.Value));
    }

    /// <summary>A queued write, applied to the replica at once; what the page shows of it comes from the change it makes.</summary>
    private async Task WriteAsync(Func<Task> write)
    {
        try
        {
            await write();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Notice = Said(e);
            return;
        }
        Notice = null;
    }

    private static string Said(Exception e) => e is WatchRefusalException ? e.Message : Describe(e);

    /// <summary>Whether the change is the echo of this screen's own For write.</summary>
    private bool Echoed(ReplicaChange change)
    {
        if (change.Rows is not { Count: 1 } rows || !rows.TryGetValue("item", out var keys) || holder?.Id is not { } mine
            || keys.Count != 1 || !keys.Contains(new RowKey(mine)))
            return false;
        lock (gate)
        {
            if (echoes == 0) return false;
            echoes--;
            return true;
        }
    }

    private async Task StarAsync()
    {
        if (!loaded || !IsShown)
        {
            Changed();
            return;
        }
        var profile = signedIn.ProfileId;
        IsFavorite = await signedIn.Sync.Replica.ReadAsync(db => CatalogRows.IsFavorite(db, profile, id));
    }

    /// <summary>
    /// A watch change: one naming a row of this page (an episode counts for its season and show)
    /// reads the page's watching again, in place, and only while it is shown; another is passed over.
    /// </summary>
    private async Task WatchedAsync(ReplicaChange change)
    {
        if (!loaded || change.Ids is not { } ids)
        {
            Changed();
            return;
        }
        var named = await signedIn.Sync.Replica.ReadAsync(db => db.Rows($"""
            SELECT i.id, i.parent_id, p.parent_id AS grand FROM item i LEFT JOIN item p ON p.id = i.parent_id
            WHERE {ReplicaRows.InIds("i.id", "?1")}
            """, r => new[] { ReplicaRows.Id(r, "id"), ReplicaRows.Id(r, "parent_id"), ReplicaRows.Id(r, "grand") }.OfType<Guid>().ToList(),
            ReplicaRows.Json(ids)).SelectMany(x => x).ToHashSet());
        if (!named.Overlaps(watching)) return;
        if (!IsShown)
        {
            Changed();
            return;
        }
        var (profile, read, kids, runs) = (signedIn.ProfileId, item!, children, Runs);
        ShowWatch(await signedIn.Sync.Replica.ReadAsync(db => ReadWatch(db, profile, Kind, read, kids, runs)));
    }

    /// <summary>A move of this show's run reads the page's watching again, in place, and only while it is shown.</summary>
    private async Task RunAsync(ReplicaChange change)
    {
        if (!loaded || Kind is not (DetailKind.Show or DetailKind.Season) || !change.Names("show_progress", new RowKey(signedIn.ProfileId, ShowId))) return;
        if (!IsShown)
        {
            Changed();
            return;
        }
        var (profile, read, kids, runs) = (signedIn.ProfileId, item!, children, Runs);
        ShowWatch(await signedIn.Sync.Replica.ReadAsync(db => ReadWatch(db, profile, Kind, read, kids, runs)));
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        var today = Pages.Today(signedIn);
        var runs = Runs;
        var read = await signedIn.Sync.Replica.ReadAsync(db => Read(db, profile, new DateOnly(today.Year, today.Month, today.Day), runs));
        cancel.ThrowIfCancellationRequested();
        Show(read);
    }

    private sealed record Loaded(
        Item Item, DetailKind Kind, Item? Show, Item? Season, List<Item> Children, Watching Watch, bool Favorite, ItemCredits? Credits,
        ItemRelated? Related, List<OccasionShelf> Occasions, IReadOnlyDictionary<Guid, Mark> ShelfMarks, IReadOnlyDictionary<Guid, WatchState> NeighborStates,
        List<MediaFile> Files);

    /// <summary>What a page says of watching: the saved place of a movie or episode, the progress of a show, the marks of a season's episodes, and what Play starts.</summary>
    private sealed record Watching(
        WatchState? State, ShowProgress? Progress, IReadOnlyDictionary<Guid, Mark> Marks, Item? Target, WatchState? TargetState, int Step,
        IReadOnlyDictionary<Guid, WatchState>? States = null, PlayButton? Button = null);

    private Loaded Read(SqliteConnection db, Guid profile, DateOnly day, bool runs)
    {
        var read = CatalogRows.Item(db, profile, id) ?? throw new InvalidOperationException("This title is not available.");
        var kind = read.Kind switch
        {
            ItemKind.Movie => DetailKind.Movie,
            ItemKind.Show => DetailKind.Show,
            ItemKind.Season => DetailKind.Season,
            ItemKind.Episode => DetailKind.Episode,
            _ => throw new InvalidOperationException("This is not a movie, show, season or episode."),
        };
        var title = kind is DetailKind.Movie or DetailKind.Episode;
        var show = kind is DetailKind.Season or DetailKind.Episode && read.ShowId is { } showId ? CatalogRows.Item(db, profile, showId) : null;
        var season = kind == DetailKind.Episode && read.ParentId is { } seasonId ? CatalogRows.Item(db, profile, seasonId) : null;
        var kids = kind is DetailKind.Show or DetailKind.Season ? CatalogRows.Children(db, profile, id) : [];
        var occasions = kind == DetailKind.Movie ? DetailRows.OccasionShelves(db, profile, DetailRows.ActiveOccasions(db, profile, day, id), id) : [];
        var related = title ? DetailRows.Related(db, profile, id, read.Kind!.Value) : null;
        var around = new[] { related?.Next, related?.Previous }.OfType<Item>().ToList();
        return new Loaded(read, kind, show, season, kids, ReadWatch(db, profile, kind, read, kids, runs), CatalogRows.IsFavorite(db, profile, id),
            kind != DetailKind.Season ? CatalogRows.Credits(db, profile, id) : null,
            related, occasions, ReplicaMarks.Read(db, profile, [.. occasions.SelectMany(o => o.Items), .. around]),
            ReplicaRows.WatchStates(db, profile, around.Select(n => n.Id!.Value)).ToDictionary(s => s.ItemId!.Value),
            title ? DetailRows.Files(db, id) : []);
    }

    private static Watching ReadWatch(SqliteConnection db, Guid profile, DetailKind kind, Item read, List<Item> kids, bool runs)
    {
        var id = read.Id!.Value;
        Item? Target(Guid? next) => next is { } n ? ReplicaRows.ItemsByIds(db, profile, [n]).FirstOrDefault() : null;
        WatchState? StateOf(Item? of) => of is null ? null : ReplicaRows.WatchStates(db, profile, [of.Id!.Value]).FirstOrDefault();
        IReadOnlyDictionary<Guid, Mark> none = new Dictionary<Guid, Mark>();
        switch (kind)
        {
            case DetailKind.Show:
                var progress = CatalogRows.ShowProgress(db, profile, [id], runs).FirstOrDefault();
#pragma warning disable CS0618
                var next = Target(runs ? progress?.PlayButton?.EpisodeId : progress?.NextEpisodeId);
#pragma warning restore CS0618
                return new Watching(null, progress, none, next, StateOf(next), progress?.WatchStep ?? WatchSteps.Unwatched, Button: progress?.PlayButton);
            case DetailKind.Season:
                var marks = ReplicaMarks.Read(db, profile, [read, .. kids]);
                var pressed = runs && read.ShowId is { } showId
                    ? CatalogRows.ShowProgress(db, profile, [showId], runs: true).FirstOrDefault()?.SeasonProgress?.FirstOrDefault(p => p.SeasonId == id)?.PlayButton : null;
                var target = runs ? kids.FirstOrDefault(k => k.Id == pressed?.EpisodeId) : SeasonTarget(kids, marks);
                var states = ReplicaRows.WatchStates(db, profile, kids.Select(k => k.Id!.Value)).ToDictionary(s => s.ItemId!.Value);
                return new Watching(null, null, marks, target, states.GetValueOrDefault(target?.Id ?? Guid.Empty), marks.GetValueOrDefault(id)?.Step ?? WatchSteps.Watched, states, pressed);
            default:
                var saved = StateOf(read);
                return new Watching(saved, null, none, null, null, saved is null ? WatchSteps.Unwatched : Mark.Of(saved, read).Step);
        }
    }

    /// <summary>Everything is read: shows it in one go.</summary>
    private void Show(Loaded read)
    {
        var (it, kind, show) = (read.Item, read.Kind, read.Show);
        item = it;
        children = read.Children;
        files = read.Files;
        loaded = true;
        Kind = kind;
        OnPropertyChanged(nameof(PreviousLabel));
        OnPropertyChanged(nameof(NextLabel));
        Heading(it, kind, show, read.Watch.Progress, children);
        EyebrowLinks = kind switch
        {
            DetailKind.Season => Links((show, Titles.Title)),
            DetailKind.Episode => Links((show, Titles.Title), (read.Season, Titles.SeasonTitle)),
            _ => [],
        };
        GuestStars = kind == DetailKind.Episode ? Words.List((read.Credits?.Cast ?? []).Take(3).Select(c => c.Name)) : "";
        Overview = it.Metadata?.Overview;
        Poster = it.PosterUrl;
        Backdrop = it.BackdropUrl ?? show?.BackdropUrl;
        IsUnavailable = it.Unavailable == true;
        IsFavorite = read.Favorite;
        ShowFor(kind is DetailKind.Movie or DetailKind.Show ? it : show);
        OnPropertyChanged(nameof(CanGoToShow));
        OnPropertyChanged(nameof(CanGoToSeason));

        var editions = (it.Editions ?? []).Where(e => e.Id is not null)
            .Select(e => new EditionChoice(e.Id!.Value, string.IsNullOrWhiteSpace(e.Name) ? "Standard" : e.Name!, EditionLine(e)) { Label = EditionLabel(e) }).ToList();
        Editions.Patch(editions, e => e.Id);
        OnPropertyChanged(nameof(HasEditions));
        var saved = read.Watch.State?.PositionMs is > 0 ? editions.FirstOrDefault(e => e.Id == read.Watch.State.EditionId) : null;
        defaultEdition = it.Editions?.FirstOrDefault(e => e.IsDefault == true)?.Id;
        var fallback = defaultEdition is { } d ? editions.FirstOrDefault(e => e.Id == d) : null;
        state = read.Watch.State;
        SelectedEdition = saved ?? editions.FirstOrDefault(e => e.Id == SelectedEdition?.Id) ?? fallback ?? editions.FirstOrDefault();

        Cast.Patch((read.Credits?.Cast ?? []).Select(c => Cards.Person(c.PersonId, c.Name, c.HeadshotUrl, c.Character)).OfType<Card>().DistinctBy(c => c.Key).ToList(), c => c.Key);
        Crew.Patch(MergeCrew(read.Credits?.Crew ?? []), c => c.Key);
        RelatedShelves.Patch((read.Related?.Collections ?? []).Where(r => r.Collection?.Id is not null)
            .Select(r => new HomeShelf(r.Collection!.Id!.ToString()!, r.Collection.Name ?? "",
                (r.Items ?? []).Where(i => i.Id != id).Select(i => Cards.Item(i)).OfType<Card>().ToList(),
                new CollectionRoute(r.Collection.Id!.Value), $"See all {r.Collection.Name}")).Where(s => s.Cards.Count > 0).ToList(), s => s.Key);
        OccasionShelves.Patch([.. read.Occasions.Select(o => new HomeShelf(o.Occasion.Id!.ToString()!, o.Occasion.Name ?? "",
            o.Items.Select(i => Cards.Item(i, read.ShelfMarks)).OfType<Card>().ToList(), new OccasionRoute(o.Occasion.Id!.Value), $"See all {o.Occasion.Name}"))], s => s.Key);
        CollectionLinks = (read.Related?.Collections ?? []).Where(r => r.Collection?.Id is not null)
            .Select(r => new DetailLink(r.Collection!.Name ?? "", new CollectionRoute(r.Collection.Id!.Value))).ToList();
        Previous = Neighbor(read.Related?.Previous);
        Next = Neighbor(read.Related?.Next);
        Neighbors = [.. new[] { ("Next", read.Related?.Next), ("Previous", read.Related?.Previous) }
            .Where(n => n.Item2?.Id is not null)
            .Select(n => new NeighborRow($"{n.Item1} {(n.Item2!.Kind == ItemKind.Episode ? "episode" : "film")}", NeighborAsRow(n.Item2, read)))];

        ShowWatch(read.Watch);
        ShowAudio();
        _ = PlayabilityAsync();
    }

    private static List<DetailLink> Links(params (Item? Item, Func<Item, string> Name)[] pages) =>
        [.. pages.Where(p => p.Item?.Id is not null).Select((p, i) => new DetailLink(p.Name(p.Item!), new ItemRoute(p.Item!.Id!.Value)) { Lead = i > 0 ? Words.Separator : "" })];

    /// <summary>The For mark and name of the holder, the movie or show a For write lands on.</summary>
    private void ShowFor(Item? of)
    {
        holder = of;
        ForSetting = of?.Audience;
        ForName = of?.ShownAudience is { } shown ? ForChoice.Titles.FirstOrDefault(c => c.Audience == shown)?.Name : null;
        OnPropertyChanged(nameof(CanSetFor));
    }

    /// <summary>Shows what the page says of watching, leaving the rest as it is.</summary>
    private void ShowWatch(Watching watch)
    {
        (state, progress, targetItem, targetState, button) = (watch.State, watch.Progress, watch.Target, watch.TargetState, watch.Button);
        marksWatched = Kind is DetailKind.Movie or DetailKind.Episode && watch.State?.PositionMs is > 0 || !WatchSteps.IsWatched(watch.Step);
        WatchStep = watch.Step;
        OnPropertyChanged(nameof(WatchedLabel));
        var seasonMarks = progress?.SeasonProgress?.Where(p => p.SeasonId is not null).ToDictionary(p => p.SeasonId!.Value) ?? [];
        Seasons.Patch(Kind == DetailKind.Show
            ? children.Select(s => Cards.Item(s, seasonMarks.GetValueOrDefault(s.Id ?? Guid.Empty)?.WatchStep ?? WatchSteps.Watched,
                subtitle: Titles.SeasonLine(s, seasonMarks.GetValueOrDefault(s.Id ?? Guid.Empty)?.Episodes ?? 0, item!.Metadata?.RuntimeMinutes))).OfType<Card>().ToList()
            : [], c => c.Key);
        Episodes.Patch(Kind == DetailKind.Season
            ? children.Select(e => Row(e, watch.Marks.GetValueOrDefault(e.Id!.Value) ?? Mark.None, null, current: e.Id == watch.Target?.Id,
                left: watch.States?.GetValueOrDefault(e.Id!.Value) is { } saved ? Left(e, saved) : null)).ToList()
            : [], r => r.Id);
        NextUp = watch.Target is null ? null : Row(watch.Target, watch.TargetState is null ? Mark.None : Mark.Of(watch.TargetState, watch.Target), watch.TargetState);

        watching = [id];
        foreach (var child in children) if (child.Id is { } c) watching.Add(c);
        if (watch.Target?.Id is { } t) watching.Add(t);
        if ((Kind == DetailKind.Show ? id : item?.ShowId) is { } s) watching.Add(s);
        Refresh();
    }

    /// <summary>Audio's tracks from the file of the chosen edition, keeping a pick that file holds.</summary>
    private void ShowAudio()
    {
        var copy = item?.Editions?.FirstOrDefault(e => e.Id == SelectedEdition?.Id)?.Copies?.FirstOrDefault()?.MediaFileId;
        var file = files.FirstOrDefault(f => f.Id is not null && f.Id == copy) ?? files.FirstOrDefault();
        var audio = (file?.Tracks ?? []).Where(t => t.Kind == TrackKind.Audio && t.Id is not null).OrderBy(t => t.StreamIndex ?? 0).ToList();
        List<AudioChoice> choices = audio.Count > 1 ? [.. audio.Select(t => new AudioChoice(t.Id!.Value, MediaText.TrackLabel(t)))] : [];
        if (choices.All(c => c.Id != audioPick)) audioPick = null;
        var shown = audioPick ?? MediaText.DefaultAudio(audio)?.Id;
        showingAudio = true;
        AudioTracks.Patch(choices, c => c.Id);
        SelectedAudio = choices.FirstOrDefault(c => c.Id == shown);
        showingAudio = false;
        OnPropertyChanged(nameof(HasAudioChoices));
        shownFile = file;
        ShowDetails();
    }

    /// <summary>The details lines and the format line, from the file Play starts and the track it plays.</summary>
    private void ShowDetails()
    {
        var tracks = shownFile?.Tracks ?? [];
        var audio = tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio && t.Id is not null && t.Id == audioPick) ?? MediaText.DefaultAudio(tracks);
        var episode = Kind == DetailKind.Episode;
        FormatLine = MediaText.FormatLine(shownFile);
        FormatParts = MediaText.FormatParts(shownFile);
        PlayabilityLine = MediaText.Playability(verdict);
        PlayabilityDirect = verdict == Verdict.Direct_play;
        Details = MediaText.Details(shownFile, audio, episode);
        TvDetails = (GuestStars.Length > 0 ? new[] { new DetailRow("Guest stars", GuestStars) } : Array.Empty<DetailRow>()).Concat(MediaText.Details(shownFile, audio, episode, verdict)).ToList();
    }

    /// <summary>Asks the server how this device plays a movie or episode, once, while it answers; the line stays empty otherwise.</summary>
    private async Task PlayabilityAsync()
    {
        if (snapshot is not { } device || Kind is not (DetailKind.Movie or DetailKind.Episode) || verdict is not null || asking || !signedIn.Plays(id)) return;
        asking = true;
        try
        {
            verdict = await PlayabilityCheck.AskAsync(signedIn, id, device);
        }
        finally
        {
            asking = false;
        }
        if (verdict is not null) ShowDetails();
    }

    private Card? Neighbor(Item? neighbor) =>
        neighbor is null ? null
        : neighbor.Kind == ItemKind.Episode
            ? Cards.Item(neighbor, subtitle: Words.Join(Titles.EpisodeCode(neighbor), Titles.EpisodeTitle(neighbor)))
            : Cards.Item(neighbor);

    private void Heading(Item read, DetailKind kind, Item? show, ShowProgress? progress, List<Item> children)
    {
        var genres = Words.List((read.Genres ?? []).Select(g => g.Name));
        var rating = Titles.ContentRating(kind is DetailKind.Movie or DetailKind.Show ? read : show);
        Rating = rating;
        switch (kind)
        {
            case DetailKind.Movie:
                Title = Titles.Title(read);
                HeadingTitle = Titles.WithYear(Title, Titles.Year(read));
                Eyebrow = null;
                facts = Words.Join(Titles.MovieLine(read), rating, genres);
                headFacts = Words.Join(TimeText.Runtime(read.Metadata?.RuntimeMinutes), genres);
                break;
            case DetailKind.Show:
                Title = Titles.Title(read);
                HeadingTitle = Titles.WithYear(Title, Titles.Year(read));
                Eyebrow = null;
                var seasons = progress?.Seasons ?? children.Count;
                facts = Words.Join(Titles.ShowLine(read, seasons), rating, genres);
                headFacts = Words.Join(Titles.ShowLine(read, seasons), genres);
                break;
            case DetailKind.Season:
                Title = Titles.SeasonTitle(read);
                HeadingTitle = Titles.WithYear(Title, Titles.Year(read) ?? (children.FirstOrDefault() is { } first ? Titles.Year(first) : null));
                Eyebrow = show is null ? read.ShowTitle : Titles.Title(show);
                facts = Words.Join(Titles.SeasonLine(read, children.Count, show?.Metadata?.RuntimeMinutes, children.FirstOrDefault()), rating);
                headFacts = Words.Join(
                    TimeText.Runtime(read.Metadata?.RuntimeMinutes ?? show?.Metadata?.RuntimeMinutes ?? children.FirstOrDefault()?.Metadata?.RuntimeMinutes),
                    children.Count > 0 ? Words.Count(children.Count, "episode") : null);
                break;
            default:
                Title = Titles.EpisodeTitle(read) ?? Titles.EpisodeCode(read);
                HeadingTitle = read.EpisodeNumber is { } number ? $"{number}. {Titles.Title(read)}" : Titles.Title(read);
                Eyebrow = Words.Join(show is null ? read.ShowTitle : Titles.Title(show), Titles.EpisodeCode(read));
                facts = Words.Join(Titles.EpisodeLine(read, true), rating);
                headFacts = Titles.EpisodeLine(read, true);
                break;
        }
        Line = facts;
        Facts = headFacts;
    }

    /// <summary>Play, Start over, Shuffle and Dismiss from the item, its saved place and the chosen edition.</summary>
    private void Refresh()
    {
        if (item is null) return;
        if (Kind is DetailKind.Movie or DetailKind.Episode)
        {
            var inProgress = state?.PositionMs is > 0;
            // A place naming no edition belongs to the default one; with fewer than two editions it belongs to the only one.
            var mine = inProgress && (!HasEditions || SelectedEdition is null || (state!.EditionId ?? defaultEdition) == SelectedEdition.Id);
            var edition = HasEditions ? SelectedEdition?.Id : null;
            play = new PlayRequest(id) { EditionId = edition, AudioTrackId = audioPick, PositionMs = inProgress && !mine ? 0 : null };
            startOver = mine ? new PlayRequest(id) { EditionId = edition, AudioTrackId = audioPick, PositionMs = 0 } : null;
            PlayLabel = mine ? "Resume" : "Play";
            var left = mine ? Left(item, state!) : null;
            Line = Words.Join(facts, left);
            Facts = Words.Join(headFacts, left);
            PlayLine = Words.Join(Kind == DetailKind.Episode ? Titles.EpisodeCode(item) : null, Kind == DetailKind.Episode ? Titles.EpisodeTitle(item) : null);
            CanPlay = !IsUnavailable;
            HasPlay = true;
            PlaySpan = "";
            ResumePercent = mine ? Done(item, state!) : 0;
            CanStartOver = mine;
            CanDismiss = mine;
            CanShuffle = false;
            PlaysChanged();
            return;
        }
        var target = NextUp;
        var resumes = target is not null && targetState?.PositionMs is > 0;
        // On a server with show-runs the button is the show's own: it starts, continues or restarts the run.
        var running = Runs;
        play = target is null ? null : new PlayRequest(target.Id) { EditionId = resumes ? targetState!.EditionId : null, ShowId = running ? ShowId : null };
        startOver = null;
        PlayLabel = running && button is not null ? RunWords.Of(button.State) : resumes ? "Resume" : "Play";
        PlayLine = target is null ? "" : Words.Join(target.Code, target.Title, resumes && targetItem is not null ? Left(targetItem, targetState!) : null);
        CanPlay = target is not null && !target.Unavailable;
        HasPlay = target is not null;
        PlaySpan = targetItem is null ? "" : Words.Join(Titles.EpisodeCode(targetItem), Titles.EpisodeTitle(targetItem));
        ResumePercent = 0;
        Facts = Words.Join(headFacts, resumes && targetItem is not null ? Left(targetItem, targetState!) : null);
        CanStartOver = false;
        CanDismiss = running && button?.State == PlayButtonState.Active_run;
        CanShuffle = Kind == DetailKind.Show ? children.Count > 0 : children.Any(e => e.Unavailable != true);
        PlaysChanged();
    }

    /// <summary>How far into the item's runtime its saved place is, as a percent; 0 without a place or a runtime.</summary>
    private static double Done(Item item, WatchState state) =>
        state.PositionMs is > 0 and var position && item.Metadata?.RuntimeMinutes is > 0 and var minutes
            ? Math.Min(100, position * 100.0 / (minutes * 60_000L))
            : 0;

    private static string? Left(Item item, WatchState state) =>
        state.PositionMs is > 0 and var position && (item.Metadata?.RuntimeMinutes is > 0 and var minutes ? minutes * 60_000L : (long?)null) is { } length
            ? TimeText.Left(Math.Max(0, length - position))
            : null;

    private static EpisodeRow Row(Item episode, Mark mark, WatchState? saved, bool current = false, string? left = null) =>
        new(
            episode.Id!.Value,
            Titles.EpisodeCode(episode),
            Titles.EpisodeTitle(episode) ?? Titles.EpisodeCode(episode),
            episode.Metadata?.Overview,
            Titles.EpisodeLine(episode, true, left),
            episode.PosterUrl,
            mark.Step,
            episode.Unavailable == true,
            new ItemRoute(episode.Id!.Value),
            new PlayRequest(episode.Id!.Value) { EditionId = saved?.PositionMs is > 0 ? saved.EditionId : null },
            $"{episode.EpisodeNumber ?? 0}. {Titles.Title(episode)}",
            current);

    /// <summary>A neighbor as a row that names no number, a film's picture its backdrop.</summary>
    private static EpisodeRow NeighborAsRow(Item neighbor, Loaded read)
    {
        var saved = read.NeighborStates.GetValueOrDefault(neighbor.Id!.Value);
        var row = Row(neighbor, read.ShelfMarks.GetValueOrDefault(neighbor.Id!.Value) ?? Mark.None, saved, left: saved is null ? null : Left(neighbor, saved));
        return row with { ListTitle = Titles.Title(neighbor), Artwork = neighbor.Kind == ItemKind.Episode ? neighbor.PosterUrl : neighbor.BackdropUrl ?? neighbor.PosterUrl };
    }

    private static string EditionLabel(Edition edition) =>
        Words.Join(
            string.IsNullOrWhiteSpace(edition.Name) ? "Standard" : edition.Name,
            edition.RuntimeMs is { } ms ? TimeText.Runtime((int)((ms + 30_000) / 60_000)) : null,
            Words.List((edition.Copies ?? []).Select(c => c.Quality).Distinct()));

    private static string? EditionLine(Edition edition)
    {
        var best = (edition.Copies ?? []).Where(c => c.Unavailable != true).OrderByDescending(c => c.Height ?? 0).ThenByDescending(c => c.Width ?? 0).FirstOrDefault();
        return Words.Join(
            edition.RuntimeMs is > 0 and var ms ? TimeText.Runtime((int)(ms / 60_000)) : null,
            best is null ? null : best.Quality ?? MediaText.Quality(best.Width, best.Height));
    }

    private static List<Card> MergeCrew(List<Credit> crew) =>
        crew.Where(c => c.PersonId is not null)
            .GroupBy(c => c.PersonId!.Value)
            .Select(g => Cards.Person(g.Key, g.First().Name, g.First().HeadshotUrl, Words.List(g.Select(c => c.Job).Distinct())))
            .OfType<Card>().ToList();

    /// <summary>
    /// The episode in progress (the latest played of several), else the one after the latest played that
    /// is watched, else the first unwatched, else the first.
    /// </summary>
    internal static Item? SeasonTarget(List<Item> pool, IReadOnlyDictionary<Guid, Mark> marks)
    {
        Mark Of(Item e) => marks.GetValueOrDefault(e.Id!.Value) ?? Mark.None;
        var progress = pool.Where(e => WatchSteps.IsPartial(Of(e).Step)).OrderByDescending(e => Of(e).LastPlayed).FirstOrDefault();
        if (progress is not null) return progress;
        var last = pool.Where(e => WatchSteps.IsWatched(Of(e).Step)).OrderByDescending(e => Of(e).LastPlayed).FirstOrDefault();
        if (last is not null && pool.IndexOf(last) + 1 < pool.Count) return pool[pool.IndexOf(last) + 1];
        return pool.FirstOrDefault(e => !WatchSteps.IsWatched(Of(e).Step)) ?? pool.FirstOrDefault();
    }
}

internal static class Shuffling
{
    /// <summary>A uniformly random order of ids (Fisher-Yates).</summary>
    public static List<Guid> Order(List<Guid> ids, Random random)
    {
        var order = ids.ToList();
        for (var i = order.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        return order;
    }
}
