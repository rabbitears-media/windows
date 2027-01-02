using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>
/// One row of Home: a heading and its tiles. <see cref="SeeAll"/> opens the whole of what the row shows
/// part of (an occasion's titles), which <see cref="SeeAllLabel"/> names for a screen reader. On now also
/// holds its stations' tiles (<see cref="Stations"/>), whose <see cref="Cards"/> are theirs.
/// </summary>
public sealed record HomeShelf(string Key, string Title, IReadOnlyList<Card> Cards, Route? SeeAll = null, string? SeeAllLabel = null,
    IReadOnlyList<StationTile>? Stations = null)
{
    public bool Equals(HomeShelf? other) =>
        other is not null && Key == other.Key && Title == other.Title && SeeAll == other.SeeAll && SeeAllLabel == other.SeeAllLabel
        && Cards.SequenceEqual(other.Cards) && (Stations ?? []).SequenceEqual(other.Stations ?? []);

    public override int GetHashCode() => HashCode.Combine(Key, Title, Cards.Count);
}

/// <summary>The latest thing in progress, drawn large over the page with Resume and Details.</summary>
public sealed record HomeHero(
    Guid ItemId,
    string Title,
    string Line,
    string? ContainerLine,
    double? Progress,
    string? Artwork,
    Route Details,
    PlayRequest Resume);

/// <summary>
/// Home as the server assembles it for the active profile, drawn from the answer this device kept and
/// laid over the replica (<see cref="HomeAnswer"/>): a hero from Continue watching, then each row in
/// the profile's order. The server is asked on showing, for the whole of Home whenever its libraries,
/// profiles or stations change (a second after the last change of a burst), the app returns to the
/// foreground or the local day turns over, and for the watching rows alone when a watch change names
/// what Home shows, or otherwise at most once a minute. On now is asked alone when a program of a
/// station it shows starts or ends. A failed ask leaves what shows, and nothing is asked while Home is
/// hidden: what moved is asked once when it is shown again.
/// </summary>
public sealed partial class HomeViewModel : ScreenViewModel
{
    private static readonly HomeRowKind[] Watching = [HomeRowKind.Continue_watching, HomeRowKind.Next_up, HomeRowKind.On_now];

    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan Period = TimeSpan.FromSeconds(60);

    private readonly SignedIn signedIn;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string, PlayRequest> plays = [];
    private readonly HashSet<Guid> dismissed = [];
    private readonly HashSet<Guid> continuing = [];
    private readonly HashSet<Guid> following = [];
    private List<HomeRow> rows = [];
    private HashSet<Guid> shown = [];
    private bool loaded;
    private bool whole = true;
    private bool watchOwed;
    private bool settlePending;
    private int loads;
    private int fulls;
    private DateOnly day;
    private DateTimeOffset askedAt;
    private DateTimeOffset? airAt;
    private CancellationTokenSource? midnight;
    private CancellationTokenSource? settling;
    private CancellationTokenSource? pacing;
    private CancellationTokenSource? airing;

    public HomeViewModel(SignedIn signedIn, HomeRoute _)
    {
        this.signedIn = signedIn;
        Follow(signedIn.Sync.Replica.OnChange(Heard));
        signedIn.Sync.Foregrounded += Changed;
    }

    [ObservableProperty]
    public partial HomeHero? Hero { get; private set; }

    /// <summary>"Also in progress": the rest of Continue watching beside the hero, at most three; empty without one.</summary>
    public ObservableCollection<Card> AlsoInProgress { get; } = [];

    public string AlsoInProgressTitle => "Also in progress";

    /// <summary>Every row after the hero, in the profile's order.</summary>
    public ObservableCollection<HomeShelf> Shelves { get; } = [];

    /// <summary>The server answered or failed and Home has nothing to show: say <see cref="EmptyText"/>.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    public string EmptyText => "Nothing here yet.";

    /// <summary>
    /// The rows are as a launch shows them, which its splash waits on: the server has answered or
    /// failed, or kept rows have waited <see cref="LaunchProgress.Fresh"/> for it.
    /// </summary>
    [ObservableProperty]
    public partial bool Ready { get; private set; }

    partial void OnReadyChanged(bool value)
    {
        if (value) signedIn.Launching?.HandOff();
    }

    /// <summary>Plays what a tile of Continue watching or Next up plays: its playlist or collection resumes; else the title as it left off.</summary>
    [RelayCommand]
    private void Play(Card card)
    {
        var request = plays.TryGetValue(card.Key, out var kept) ? kept : card.Route is ItemRoute item ? new PlayRequest(item.ItemId) : null;
        // Offline, a title nothing of which plays from this device opens its details instead.
        if (request is null || !signedIn.Plays(request.ItemId)) signedIn.Navigator.Go(card.Route);
        else signedIn.Navigator.Go(new PlayerRoute(request));
    }

    /// <summary>What Play starts for a tile of Continue watching or Next up, in its playlist or collection; null for any other.</summary>
    internal PlayRequest? PlayOf(Card card) => plays.GetValueOrDefault(card.Key);

    [RelayCommand]
    private void Resume()
    {
        if (Hero is { } hero) signedIn.Navigator.Go(new PlayerRoute(hero.Resume));
    }

    [RelayCommand]
    private void ShowDetails()
    {
        if (Hero is { } hero) signedIn.Navigator.Go(hero.Details);
    }

    /// <summary>
    /// Takes a title or video out of Continue watching and Next up, keeping whether it was watched; at
    /// once here, and offline too.
    /// </summary>
    [RelayCommand]
    private async Task DismissAsync(Card card)
    {
        if (!Guid.TryParse(card.Key, out var id)) return;
        try
        {
            await signedIn.Sync.Queue.DismissWatchStateAsync(id, signedIn.ProfileId);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Notice = Describe(e);
            return;
        }
        Notice = null;
        Hide(id);
    }

    /// <summary>
    /// Whether the menu of a tile or the hero offers Dismiss: what is in Continue watching, and on a
    /// server with runs what is in Next up, whose run Dismiss ends.
    /// </summary>
    internal bool Dismisses(object? row) => row switch
    {
        HomeHero => true,
        Card card when Guid.TryParse(card.Key, out var id) => continuing.Contains(id) || following.Contains(id) && signedIn.Features.Has(ServerFeatures.ShowRuns),
        _ => false,
    };

    /// <summary>
    /// Drops a dismissed title from both rows at once, and keeps it out of what the server answers until
    /// an answer no longer has it.
    /// </summary>
    internal void Hide(Guid id)
    {
        dismissed.Add(id);
        Show(rows);
    }

    /// <summary>A dismissed title a fresh answer no longer lists has been dismissed there too.</summary>
    private void Forgive(IEnumerable<HomeRow> answer)
    {
        var listed = answer.Where(r => r.Kind is HomeRowKind.Continue_watching or HomeRowKind.Next_up).SelectMany(r => r.Entries ?? [])
            .SelectMany(e => new[] { e.Item?.Id, e.Video?.Id }).OfType<Guid>().ToHashSet();
        dismissed.RemoveWhere(id => !listed.Contains(id));
    }

    /// <summary>Why the last Dismiss failed; null after one that works.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    private DateTimeOffset Now => signedIn.Time.GetUtcNow();

    private string Key => HomeAnswer.Key(signedIn.ProfileId, signedIn.ServerIdentity);

    private void Heard(ReplicaChange change)
    {
        switch (change.Group)
        {
            case ReplicaGroup.Library or ReplicaGroup.Household or ReplicaGroup.Stations:
                Settle();
                break;
            case ReplicaGroup.Watched or ReplicaGroup.Progress:
                Watched(change);
                break;
        }
    }

    /// <summary>A commit of a burst: Home is asked for whole a second after the last.</summary>
    private void Settle()
    {
        StopSettling();
        if (!IsShown)
        {
            Changed();
            return;
        }
        settlePending = true;
        var cancel = (settling = new CancellationTokenSource()).Token;
        _ = SettleAsync(cancel);
    }

    private async Task SettleAsync(CancellationToken cancel)
    {
        try
        {
            await Task.Delay(Settled, signedIn.Time, cancel);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        settlePending = false;
        Changed();
    }

    private void StopSettling()
    {
        settling?.Cancel();
        settling = null;
    }

    /// <summary>A watch change names what Home shows at once; any other waits out a minute since the last ask.</summary>
    private void Watched(ReplicaChange change)
    {
        if (!IsShown)
        {
            watchOwed = true;
            return;
        }
        if (change.Ids is not { } ids || shown.Overlaps(ids)) Reread(Watching);
        else Pace();
    }

    private void Pace()
    {
        if (pacing is not null) return;
        var wait = askedAt + Period - Now;
        if (wait <= TimeSpan.Zero)
        {
            Reread(Watching);
            return;
        }
        var cancel = (pacing = new CancellationTokenSource()).Token;
        _ = PacedAsync(wait, cancel);
    }

    private async Task PacedAsync(TimeSpan wait, CancellationToken cancel)
    {
        try
        {
            await Task.Delay(wait, signedIn.Time, cancel);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        pacing = null;
        Reread(Watching);
    }

    private void StopPacing()
    {
        pacing?.Cancel();
        pacing = null;
    }

    /// <summary>Asks for kinds alone; until a whole answer has landed, for the whole.</summary>
    private void Reread(HomeRowKind[] kinds)
    {
        if (whole) Changed();
        else _ = RereadAsync(kinds);
    }

    private async Task RereadAsync(HomeRowKind[] kinds)
    {
        var mine = ++loads;
        askedAt = Now;
        Home fresh;
        try
        {
            fresh = await ReadAsync(kinds);
        }
        catch (Exception) when (!lifetime.IsCancellationRequested)
        {
            // What shows stays.
            return;
        }
        var kept = await HomeAnswer.DecodeAsync(await Task.Run(() => signedIn.Sync.Replica.Kept(Key)));
        if (mine != loads) return;
        if (kept is null)
        {
            Changed();
            return;
        }
        Forgive(fresh.Rows ?? []);
        var patched = HomeAnswer.Patched(kept, fresh.Rows ?? [], kinds);
        signedIn.Sync.Replica.Keep(Key, await HomeAnswer.EncodeAsync(patched));
        await ShowAsync(patched, mine);
    }

    private async Task<Home> ReadAsync(HomeRowKind[]? kinds) =>
        await signedIn.Api.Profiles[signedIn.ProfileId].Home.GetAsync(q =>
        {
            q.QueryParameters.Date = Pages.Today(signedIn);
            if (kinds is not null) q.QueryParameters.Rows = kinds;
        }, lifetime.Token) ?? new Home();

    public override async Task AppearAsync()
    {
        if (loaded && day != Today) Changed();
        StopWatchingDay();
        var cancel = (midnight = new CancellationTokenSource()).Token;
        _ = WatchDayAsync(cancel);
        var owed = watchOwed;
        watchOwed = false;
        var before = fulls;
        await base.AppearAsync();
        if (owed && fulls == before) Reread(Watching);
        WakeOnAir();
    }

    public override void Disappear()
    {
        StopWatchingDay();
        StopAiring();
        // What moved while Home was up is asked once when it is shown again.
        if (pacing is not null) watchOwed = true;
        StopPacing();
        base.Disappear();
        if (settlePending)
        {
            settlePending = false;
            StopSettling();
            Changed();
        }
    }

    public override void Dispose()
    {
        lifetime.Cancel();
        signedIn.Sync.Foregrounded -= Changed;
        StopWatchingDay();
        StopAiring();
        StopPacing();
        StopSettling();
        base.Dispose();
    }

    private DateOnly Today => DateOnly.FromDateTime(signedIn.Time.GetLocalNow().DateTime);

    private void StopWatchingDay()
    {
        midnight?.Cancel();
        midnight = null;
    }

    /// <summary>Waits for each local midnight while Home is shown; an early wake across a clock change finds the day unchanged and waits again.</summary>
    private async Task WatchDayAsync(CancellationToken cancel)
    {
        try
        {
            while (true)
            {
                var now = signedIn.Time.GetLocalNow();
                await Task.Delay(now.Date.AddDays(1) - now.DateTime, signedIn.Time, cancel);
                if (day != Today) Changed();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// Arms a wake for the next start or end of a program of a station On now shows, which asks for On
    /// now alone; each showing of Home sets the next.
    /// </summary>
    private void WakeOnAir()
    {
        var now = Now;
        var next = rows.Where(r => r.Kind == HomeRowKind.On_now).SelectMany(r => r.Entries ?? [])
            .SelectMany(e => new[] { e.Station?.OnAir?.Now, e.Station?.OnAir?.Next })
            .SelectMany(p => new[] { p?.StartsAt, p?.EndsAt })
            .OfType<DateTimeOffset>().Where(moment => moment > now).Select(moment => (DateTimeOffset?)moment).Min();
        if (!IsShown || next == airAt) return;
        StopAiring();
        if (next is not { } moment) return;
        airAt = moment;
        var cancel = (airing = new CancellationTokenSource()).Token;
        _ = AirAsync(moment - now, cancel);
    }

    private async Task AirAsync(TimeSpan wait, CancellationToken cancel)
    {
        try
        {
            await Task.Delay(wait, signedIn.Time, cancel);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        airAt = null;
        Reread([HomeRowKind.On_now]);
    }

    private void StopAiring()
    {
        airing?.Cancel();
        airing = null;
        airAt = null;
    }

    /// <summary>
    /// Draws the answer kept first, when nothing shows yet, and asks the server for Home whole on the local
    /// day: the kept rows stay when it does not answer, and with some the ask goes on behind the load.
    /// </summary>
    protected override async Task LoadAsync(CancellationToken cancel)
    {
        day = Today;
        whole = true;
        fulls++;
        var mine = ++loads;
        askedAt = Now;
        signedIn.Launching?.Begin(signedIn.Sync.Replica.IsEmpty ? LaunchStage.Downloading : LaunchStage.Loading);
        if (rows.Count == 0 && await HomeAnswer.DecodeAsync(await Task.Run(() => signedIn.Sync.Replica.Kept(Key))) is { } kept)
        {
            signedIn.Launching?.Begin(LaunchStage.Home);
            await ShowAsync(kept, mine);
            if (rows.Count > 0)
            {
                if (!Ready) _ = OverdueAsync();
                _ = AskAsync(mine);
                return;
            }
        }
        signedIn.Launching?.Begin(LaunchStage.Home);
        await AskAsync(mine);
    }

    private async Task OverdueAsync()
    {
        try
        {
            await Task.Delay(LaunchProgress.Fresh, signedIn.Time, lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        Ready = true;
    }

    private async Task AskAsync(int mine)
    {
        Home fresh;
        try
        {
            fresh = await ReadAsync(null);
        }
        catch (Exception) when (!lifetime.IsCancellationRequested)
        {
            // What shows stays, kept rows or none.
            if (mine != loads) return;
            loaded = true;
            Show(rows);
            Ready = true;
            return;
        }
        var bytes = await HomeAnswer.EncodeAsync(fresh);
        if (mine != loads) return;
        Forgive(fresh.Rows ?? []);
        signedIn.Sync.Replica.Keep(Key, bytes);
        loaded = true;
        if (!await ShowAsync(fresh, mine)) return;
        whole = false;
        Ready = true;
    }

    /// <summary>Shows home laid over the replica, unless a later ask began meanwhile; whether it did.</summary>
    private async Task<bool> ShowAsync(Home home, int mine)
    {
        var laid = await HomeAnswer.LaidAsync(signedIn.Sync.Replica, signedIn.ProfileId, home.Rows ?? []);
        if (mine != loads) return false;
        Show(laid);
        return true;
    }

    private void Show(List<HomeRow> read)
    {
        rows = read;
        plays.Clear();
        shown = [];
        continuing.Clear();
        following.Clear();
        foreach (var row in read.Where(r => r.Kind is HomeRowKind.Continue_watching or HomeRowKind.Next_up))
            row.Entries = [.. (row.Entries ?? []).Where(e => (e.Item?.Id ?? e.Video?.Id) is not { } id || !dismissed.Contains(id))];
        var today = Today;
        var shelves = new List<HomeShelf>();
        HomeHero? hero = null;
        var also = new List<Card>();
        foreach (var row in read)
        {
            foreach (var e in row.Entries ?? [])
                foreach (var id in new[] { e.Item?.Id, e.Video?.Id, e.Playlist?.Id, e.Collection?.Id })
                    if (id is { } known) shown.Add(known);
            var entries = row.Entries ?? [];
            if (row.Kind is HomeRowKind.Continue_watching or HomeRowKind.Next_up)
                (row.Kind == HomeRowKind.Continue_watching ? continuing : following).UnionWith(entries.Select(e => e.Item?.Id ?? e.Video?.Id).OfType<Guid>());
            switch (row.Kind)
            {
                case HomeRowKind.Continue_watching:
                    hero = entries.Select(HeroOf).FirstOrDefault(h => h is not null);
                    also.AddRange(entries.Skip(1).Select(e => InProgress(e, today)).OfType<Card>().Take(3));
                    break;
                case HomeRowKind.Next_up:
                    Add(shelves, row, "Next up", entries.Select(e => Wide(e, today, true)));
                    break;
                case HomeRowKind.On_now:
                    var tiles = entries.Select(e => e.Station is { } s ? OnNow(s) : null).OfType<StationTile>().ToList();
                    Add(shelves, row, "On now", tiles.Select(t => t.Card), stations: tiles);
                    break;
                case HomeRowKind.Occasion:
                    if (row.Occasion is { Id: { } occasion } o)
                        Add(shelves, row, string.IsNullOrWhiteSpace(o.Headline) ? o.Name ?? "" : o.Headline!, entries.Select(Poster),
                            new OccasionRoute(occasion), $"See all {o.Name}");
                    break;
                case HomeRowKind.Recently_added:
                    Add(shelves, row, "Recently added", entries.Select(Poster));
                    break;
                case HomeRowKind.New_videos:
                    Add(shelves, row, "New from your channels", entries.Select(e => e.Video is { } v ? Cards.Video(v, today) : null));
                    break;
            }
        }
        Hero = hero;
        AlsoInProgress.Patch(also, c => c.Key);
        Shelves.Patch(shelves, s => s.Key);
        IsEmpty = loaded && hero is null && shelves.Count == 0;
        WakeOnAir();
    }

    private static void Add(List<HomeShelf> shelves, HomeRow row, string title, IEnumerable<Card?> cards, Route? seeAll = null, string? label = null,
        IReadOnlyList<StationTile>? stations = null)
    {
        var list = cards.OfType<Card>().ToList();
        if (list.Count > 0) shelves.Add(new HomeShelf($"{row.Kind} {row.Occasion?.Id}".Trim(), title, list, seeAll, label, stations));
    }

    private StationTile? OnNow(Station station) =>
        Cards.Station(station, signedIn.Time.LocalTimeZone, Now) is { } card
            ? new StationTile(station.Id!.Value, card, station.Smart == true, station.Kind == PlaylistKind.Music)
            {
                Progress = station.OnAir is { } onAir ? StationText.OnNowFraction(onAir) : null,
            }
            : null;

    private static Card? Poster(HomeEntry e) =>
        e.Item is { } item
            ? Cards.Item(item, item.Kind == ItemKind.Show ? e.ShowProgress?.WatchStep ?? WatchSteps.Watched : e.WatchState?.WatchStep ?? WatchSteps.Unwatched,
                e.ShowProgress?.Seasons ?? 0)
            : null;

    /// <summary>"4 of 27 in MCU Chronological" for a title Home plays inside a playlist or collection.</summary>
    internal static string? ContainerLine(HomeEntry e) =>
        e is { Playlist: { } playlist, PlaylistProgress: { Status: not null } p } ? Place(p.Index, p.Count, playlist.Name)
        : e is { Collection: { } collection, CollectionProgress: { Status: not null } c } ? Place(c.Index, c.Count, collection.Name)
        : null;

    private static string Place(int? index, int? count, string? name) => $"{(index ?? 0) + 1} of {count ?? 0} in {name}";

    private static string? Left(Item item, WatchState? state) =>
        state?.PositionMs is > 0 && item.Metadata?.RuntimeMinutes is > 0 and var minutes
            ? TimeText.Left(Math.Max(0, minutes * 60_000L - state.PositionMs.Value))
            : null;

    /// <summary>A wide tile of a title or video, and what Play on it plays (also kept for <see cref="PlayCommand"/>).</summary>
    private Card? Wide(HomeEntry e, DateOnly today, bool remember)
    {
        Card? card;
        if (e.Video is { } video) card = Cards.Video(video, today, ContainerLine(e));
        else if (e.Item is { } item)
            card = Cards.WideItem(item, e.WatchState?.WatchStep ?? WatchSteps.Unwatched,
                ContainerLine(e) ?? (item.Kind == ItemKind.Episode ? Titles.EpisodeLine(item, false, Left(item, e.WatchState)) : null));
        else card = null;
        if (card is not null && remember && PlayFor(e) is { } request) plays[card.Key] = request;
        return card;
    }

    /// <summary>A row of "Also in progress": the show's or channel's name over what is left of the title or video.</summary>
    private Card? InProgress(HomeEntry e, DateOnly today)
    {
        Card? card = null;
        if (e.Video is { } video && Cards.Video(video, today, Words.Join(video.Title, Left(video))) is { } clip)
            card = clip with { Title = video.ChannelTitle ?? "" };
        else if (e.Item is { } item && Cards.WideItem(item, e.WatchState?.WatchStep ?? WatchSteps.Unwatched, ResumeLine(item, e.WatchState)) is { } title)
            card = title with { Title = Titles.Title(e.Show ?? item) };
        if (card is not null && PlayFor(e) is { } request) plays[card.Key] = request;
        return card;
    }

    private static string? Left(YouTubeVideo video) =>
        video.PositionMs is > 0 && video.DurationMs is { } d ? TimeText.Left(Math.Max(0, d - video.PositionMs.Value)) : null;

    /// <summary>"S1 E4 · Half Loop · 20m left"; a movie's is what is left, else its line.</summary>
    private static string ResumeLine(Item item, WatchState? state)
    {
        var parts = new List<string?>();
        if (item.Kind == ItemKind.Episode) parts.AddRange([Titles.EpisodeCode(item), Titles.EpisodeTitle(item)]);
        parts.Add(Left(item, state) ?? (item.Kind == ItemKind.Episode ? null : Titles.MovieLine(item)));
        return Words.Join([.. parts]);
    }

    private HomeHero? HeroOf(HomeEntry e)
    {
        var request = PlayFor(e);
        if (request is null) return null;
        var state = e.WatchState;
        if (e.Video is { } video)
            return new HomeHero(video.Id!.Value, video.Title ?? "",
                Words.Join(video.ChannelTitle, Left(video)),
                ContainerLine(e), Fraction(video.PositionMs, video.DurationMs), video.PosterUrl, new VideoRoute(video.Id!.Value), request);
        if (e.Item is not { Id: { } id } item) return null;
        var duration = item.Metadata?.RuntimeMinutes is { } m ? m * 60_000L : (long?)null;
        return new HomeHero(id, Titles.Title(e.Show ?? item), ResumeLine(item, state), ContainerLine(e), Fraction(state?.PositionMs, duration),
            (e.Show ?? item).BackdropUrl ?? (e.Show ?? item).PosterUrl, new ItemRoute(id), request);
    }

    private static double? Fraction(long? position, long? duration) =>
        position is > 0 && duration is > 0 ? Math.Min(1, (double)position.Value / duration.Value) : null;

    /// <summary>
    /// What Resume or Play starts: inside the playlist or collection the entry is the current row of,
    /// else the title or video from its saved place, in the edition that place is in.
    /// </summary>
    private static PlayRequest? PlayFor(HomeEntry e)
    {
        var id = e.Item?.Id ?? e.Video?.Id;
        if (id is not { } itemId) return null;
        var inProgress = e.WatchState?.PositionMs is > 0;
        if (e is { Playlist.Id: { } playlist, PlaylistProgress: { } p })
            return new PlayRequest(itemId) { PlaylistId = playlist, Index = p.Index };
        // A collection's movie resumes in its saved edition; a playlist's row leaves that to the player.
        if (e.Collection?.Id is { } collection)
            return new PlayRequest(itemId) { CollectionId = collection, EditionId = inProgress ? e.WatchState!.EditionId : null };
        return new PlayRequest(itemId) { EditionId = inProgress ? e.WatchState!.EditionId : null };
    }
}
