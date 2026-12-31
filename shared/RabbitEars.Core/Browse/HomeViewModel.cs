using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Browse;

/// <summary>
/// One row of Home: a heading and its tiles. <see cref="SeeAll"/> opens the whole of what the row shows
/// part of (an occasion's titles), as a last tile labeled <see cref="SeeAllLabel"/>.
/// </summary>
public sealed record HomeShelf(string Key, string Title, IReadOnlyList<Card> Cards, Route? SeeAll = null, string? SeeAllLabel = null)
{
    public bool Equals(HomeShelf? other) =>
        other is not null && Key == other.Key && Title == other.Title && SeeAll == other.SeeAll && SeeAllLabel == other.SeeAllLabel
        && Cards.SequenceEqual(other.Cards);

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
/// Home as the server assembles it for the active profile: a hero from Continue watching, then each
/// row in the server's order. A watch change naming what Home shows reads just the watching rows;
/// anything else Home was hidden for reads all of it when it is shown. Home reads all of it again when
/// the local day turns over, as occasions are the day's: at midnight while shown, else when shown again.
/// </summary>
public sealed partial class HomeViewModel : ScreenViewModel
{
    private static readonly HomeRowKind[] Watching = [HomeRowKind.Continue_watching, HomeRowKind.Next_up, HomeRowKind.On_now];

    private readonly SignedIn signedIn;
    private readonly Dictionary<string, PlayRequest> plays = [];
    private List<HomeRow> rows = [];
    private HashSet<Guid> shown = [];
    private bool loaded;
    private DateOnly day;
    private CancellationTokenSource? midnight;

    public HomeViewModel(SignedIn signedIn, HomeRoute _)
    {
        this.signedIn = signedIn;
        Follow(signedIn.Live.On(EventKind.Library, _ => Changed()));
        Follow(signedIn.Live.On(EventKind.Watch_state, e => Watched(e.ItemId)));
        Follow(signedIn.Live.On(EventKind.Progress, _ => Watched(null)));
        Follow(signedIn.Live.On(EventKind.Station, _ => Watched(null, stations: true)));
        Follow(signedIn.Live.OnResync(Changed));
    }

    [ObservableProperty]
    public partial HomeHero? Hero { get; private set; }

    /// <summary>"Also in progress": the rest of Continue watching beside the hero; empty without one.</summary>
    public ObservableCollection<Card> AlsoInProgress { get; } = [];

    public string AlsoInProgressTitle => "Also in progress";

    /// <summary>Every row after the hero, in the server's order.</summary>
    public ObservableCollection<HomeShelf> Shelves { get; } = [];

    /// <summary>The server answered and has nothing to show: say <see cref="EmptyText"/>.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    public string EmptyText => "Nothing here yet.";

    /// <summary>Plays what a tile of Continue watching or Next up plays: its playlist or collection resumes; else the title as it left off.</summary>
    [RelayCommand]
    private void Play(Card card)
    {
        if (plays.TryGetValue(card.Key, out var request)) signedIn.Navigator.Go(new PlayerRoute(request));
        else if (card.Route is ItemRoute item) signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(item.ItemId)));
        else signedIn.Navigator.Go(card.Route);
    }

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

    /// <summary>Takes a title or video out of Continue watching, keeping whether it was watched.</summary>
    [RelayCommand]
    private async Task DismissAsync(Card card)
    {
        if (!Guid.TryParse(card.Key, out var id)) return;
        signedIn.Live.Hold(EventKind.Watch_state, id);
        try
        {
            await signedIn.Api.Profiles[signedIn.ProfileId].WatchState[id].Position.DeleteAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Notice = Describe(e);
            return;
        }
        Notice = null;
        await ReloadAsync();
    }

    /// <summary>Why the last Dismiss failed; null after one that works.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    private void Watched(Guid? itemId, bool stations = false)
    {
        if (!loaded || !IsShown) Changed();
        else if (stations) Reread([HomeRowKind.On_now]);
        else if (itemId is null || shown.Contains(itemId.Value)) Reread(Watching);
    }

    private void Reread(HomeRowKind[] kinds) => _ = RereadAsync(kinds);

    private async Task RereadAsync(HomeRowKind[] kinds)
    {
        try
        {
            var fresh = await ReadAsync(kinds, CancellationToken.None);
            var ok = fresh.All(f => rows.Any(r => r.Kind == f.Kind));
            if (!ok)
            {
                Changed();
                return;
            }
            var next = rows.SelectMany(r => kinds.Contains(r.Kind!.Value) ? fresh.Where(f => f.Kind == r.Kind) : [r]).ToList();
            Show(next);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // What shows stays; the next full read corrects it.
            Changed();
        }
    }

    private async Task<List<HomeRow>> ReadAsync(HomeRowKind[]? kinds, CancellationToken cancel)
    {
        var home = await signedIn.Api.Profiles[signedIn.ProfileId].Home.GetAsync(q =>
        {
            q.QueryParameters.Date = Pages.Today(signedIn);
            if (kinds is not null) q.QueryParameters.Rows = kinds;
        }, cancel);
        // A row of a kind this client does not know is left out.
        return (home?.Rows ?? []).Where(r => r.Kind is not null).ToList();
    }

    public override Task AppearAsync()
    {
        if (loaded && day != Today) Changed();
        StopWatchingDay();
        var cancel = (midnight = new CancellationTokenSource()).Token;
        _ = WatchDayAsync(cancel);
        return base.AppearAsync();
    }

    public override void Disappear()
    {
        StopWatchingDay();
        base.Disappear();
    }

    public override void Dispose()
    {
        StopWatchingDay();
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

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        day = Today;
        var read = await ReadAsync(null, cancel);
        loaded = true;
        Show(read);
    }

    private void Show(List<HomeRow> read)
    {
        rows = read;
        plays.Clear();
        shown = [];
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
            switch (row.Kind)
            {
                case HomeRowKind.Continue_watching:
                    hero = entries.Select(HeroOf).FirstOrDefault(h => h is not null);
                    also.AddRange(entries.Skip(1).Select(e => Wide(e, today, true)).OfType<Card>());
                    break;
                case HomeRowKind.Next_up:
                    Add(shelves, row, "Next up", entries.Select(e => Wide(e, today, true)));
                    break;
                case HomeRowKind.On_now:
                    Add(shelves, row, "On now", entries.Select(e => e.Station is { } s ? Cards.Station(s) : null));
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
        IsEmpty = hero is null && shelves.Count == 0;
    }

    private static void Add(List<HomeShelf> shelves, HomeRow row, string title, IEnumerable<Card?> cards, Route? seeAll = null, string? label = null)
    {
        var list = cards.OfType<Card>().ToList();
        if (list.Count > 0) shelves.Add(new HomeShelf($"{row.Kind} {row.Occasion?.Id}".Trim(), title, list, seeAll, label));
    }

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
        if (e.Video is { } video)
        {
            var left = video.PositionMs is > 0 && video.DurationMs is { } d ? TimeText.Left(Math.Max(0, d - video.PositionMs.Value)) : null;
            card = Cards.Video(video, today, ContainerLine(e) ?? Words.Join(video.ChannelTitle, left));
        }
        else if (e.Item is { } item)
        {
            var line = item.Kind == ItemKind.Episode
                ? Titles.EpisodeLine(item, false, Left(item, e.WatchState))
                : Words.Join(Titles.MovieLine(item), Left(item, e.WatchState));
            card = Cards.WideItem(item, e.WatchState?.WatchStep ?? WatchSteps.Unwatched, ContainerLine(e) ?? line);
        }
        else card = null;
        if (card is not null && remember && PlayFor(e) is { } request) plays[card.Key] = request;
        return card;
    }

    private HomeHero? HeroOf(HomeEntry e)
    {
        var request = PlayFor(e);
        if (request is null) return null;
        var state = e.WatchState;
        if (e.Video is { } video)
            return new HomeHero(video.Id!.Value, video.Title ?? "",
                Words.Join(video.ChannelTitle, video.PositionMs is > 0 && video.DurationMs is { } d ? TimeText.Left(Math.Max(0, d - video.PositionMs.Value)) : null),
                ContainerLine(e), Fraction(video.PositionMs, video.DurationMs), video.PosterUrl, new PlayerRoute(new PlayRequest(video.Id!.Value)), request);
        if (e.Item is not { Id: { } id } item) return null;
        var parts = new List<string?>();
        if (item.Kind == ItemKind.Episode) parts.AddRange([Titles.EpisodeCode(item), Titles.EpisodeTitle(item)]);
        parts.Add(Left(item, state) ?? (item.Kind == ItemKind.Episode ? null : Titles.MovieLine(item)));
        var duration = item.Metadata?.RuntimeMinutes is { } m ? m * 60_000L : (long?)null;
        return new HomeHero(id, Titles.Title(e.Show ?? item), Words.Join([.. parts]), ContainerLine(e), Fraction(state?.PositionMs, duration),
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
