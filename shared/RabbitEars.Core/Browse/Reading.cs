using Microsoft.Data.Sqlite;
using Microsoft.Kiota.Abstractions;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>What a tile says of a title's watching: its step, and for a show its seasons and unwatched episodes.</summary>
internal sealed record Mark(int Step, int Seasons = 0, int Unwatched = 0, DateTimeOffset? LastPlayed = null)
{
    /// <summary>What a title with no watch state has: unwatched.</summary>
    public static readonly Mark None = new(WatchSteps.Unwatched, Unwatched: 1);

    /// <summary>What a show or season the profile's progress leaves out has: nothing to watch, so unmarked.</summary>
    public static readonly Mark Nothing = new(WatchSteps.Watched);

    public static Mark Of(WatchState state, Item item)
    {
        var watched = state.Watched == true;
        var step = state.WatchStep ?? WatchSteps.Title(watched, state.PositionMs ?? 0, item.Metadata?.RuntimeMinutes is { } m ? m * 60_000L : null);
        return new Mark(step, Unwatched: watched ? 0 : 1, LastPlayed: state.LastPlayedAt);
    }

    public static Mark Of(ShowProgress progress) =>
        new(progress.WatchStep ?? WatchSteps.Watched, progress.Seasons ?? 0, progress.Unwatched ?? 0, progress.LastPlayedAt);
}

/// <summary>The marks of the titles a screen shows, as the profile's watch states in the replica give them.</summary>
internal static class ReplicaMarks
{
    /// <summary>
    /// The mark of each movie, show, season and episode of items; a title without a state reads as
    /// unwatched. <paramref name="everything"/> reads every state of the profile in one pass, for a
    /// list of the whole library, where a lookup per title would cost more.
    /// </summary>
    public static Dictionary<Guid, Mark> Read(SqliteConnection db, Guid profile, IReadOnlyCollection<Item> items, bool everything = false)
    {
        var marks = new Dictionary<Guid, Mark>();
        var titles = items.Where(i => i.Kind is ItemKind.Movie or ItemKind.Episode).ToList();
        if (titles.Count > 0)
        {
            var states = ReplicaRows.WatchStates(db, profile, everything ? null : titles.Select(t => t.Id!.Value)).ToDictionary(s => s.ItemId!.Value);
            foreach (var t in titles) marks[t.Id!.Value] = states.TryGetValue(t.Id!.Value, out var s) ? Mark.Of(s, t) : Mark.None;
        }
        var shows = items.Select(i => i.Kind switch { ItemKind.Show => i.Id, ItemKind.Season => i.ShowId, _ => null }).OfType<Guid>().Distinct().ToList();
        if (shows.Count == 0) return marks;
        var progress = CatalogRows.ShowProgress(db, profile, everything ? null : shows).ToDictionary(p => p.ShowId!.Value);
        foreach (var i in items)
        {
            if (i.Kind == ItemKind.Show)
                marks[i.Id!.Value] = progress.TryGetValue(i.Id!.Value, out var p) ? Mark.Of(p) : Mark.Nothing;
            else if (i.Kind == ItemKind.Season)
                marks[i.Id!.Value] = i.ShowId is { } show && progress.TryGetValue(show, out var p)
                    && p.SeasonProgress?.FirstOrDefault(s => s.SeasonId == i.Id) is { } season
                    ? new Mark(season.WatchStep ?? WatchSteps.Watched, Unwatched: season.Unwatched ?? 0)
                    : Mark.Nothing;
        }
        return marks;
    }

    /// <summary>The titles whose marks a watch change naming ids moves: each it names, and an episode's season and show.</summary>
    public static HashSet<Guid> Moved(SqliteConnection db, IReadOnlySet<Guid> ids) =>
        db.Rows($"""
            SELECT i.id AS a, se.id AS b, sh.id AS c FROM item i LEFT JOIN item se ON se.id = i.parent_id LEFT JOIN item sh ON sh.id = se.parent_id
            WHERE {ReplicaRows.InIds("i.id", "?1")}
            """, r => new[] { ReplicaRows.Id(r, "a"), ReplicaRows.Id(r, "b"), ReplicaRows.Id(r, "c") }, ReplicaRows.Json(ids))
            .SelectMany(found => found).OfType<Guid>().ToHashSet();
}

/// <summary>
/// Paces the re-reads of a list whose order, membership or counts derive from watching: once a pace
/// after the last read, however many watch changes wait for it.
/// </summary>
internal sealed class WatchPacer(TimeProvider time, Action reread)
{
    /// <summary>How often watching elsewhere re-reads such a list.</summary>
    public static readonly TimeSpan Pace = TimeSpan.FromSeconds(60);

    private bool waiting;

    /// <summary>When the list was last read; default before the first read.</summary>
    public DateTimeOffset ReadAt { get; private set; }

    public void Read() => ReadAt = time.GetUtcNow();

    public async Task HeardAsync()
    {
        if (waiting) return;
        waiting = true;
        var wait = ReadAt + Pace - time.GetUtcNow();
        if (wait > TimeSpan.Zero) await Task.Delay(wait, time);
        waiting = false;
        reread();
    }
}

internal static class Pages
{
    /// <summary>Every page of a listing, each asked for after the last; nextOffset ends it.</summary>
    public static async Task<List<T>> AllAsync<T>(Func<int, Task<(IEnumerable<T>? Items, int? Next)>> page, CancellationToken cancel)
    {
        var all = new List<T>();
        int? offset = 0;
        while (offset is { } at)
        {
            cancel.ThrowIfCancellationRequested();
            var (items, next) = await page(at);
            all.AddRange(items ?? []);
            offset = next is { } n && n > at ? n : null;
        }
        return all;
    }

    /// <summary>The calendar day where the client is, as the server decides occasions by it.</summary>
    public static Date Today(SignedIn signedIn)
    {
        var now = signedIn.Time.GetLocalNow();
        return new Date(now.Year, now.Month, now.Day);
    }
}

/// <summary>
/// Reads the watching of the titles a screen shows. A server listing watch-state-filters is asked for
/// just those titles; an older one has no such filter, so its whole watch state is read once and kept
/// until <see cref="Reset"/>.
/// </summary>
internal sealed class WatchReader(SignedIn signedIn)
{
    private const int Chunk = 100;
    private const int Limit = 200;

    private List<WatchState>? states;
    private List<ShowProgress>? progress;

    private bool Filters => signedIn.Features.Has(ServerFeatures.WatchStateFilters);

    private Guid Profile => signedIn.ProfileId;

    public void Reset() => (states, progress) = (null, null);

    /// <summary>
    /// The mark of each movie, show, season and episode of items; a title without a state reads as unwatched.
    /// <paramref name="everything"/> reads the whole watch state at once, for a list that sorts or filters by it.
    /// </summary>
    public async Task<Dictionary<Guid, Mark>> ReadAsync(IEnumerable<Item> items, CancellationToken cancel, bool everything = false)
    {
        var byIds = Filters && !everything;
        var list = items.Where(i => i.Id is not null).ToList();
        var marks = new Dictionary<Guid, Mark>();
        var titles = list.Where(i => i.Kind is ItemKind.Movie or ItemKind.Episode).ToList();
        var shows = list.Where(i => i.Kind == ItemKind.Show).ToList();
        var seasons = list.Where(i => i.Kind == ItemKind.Season).ToList();

        if (titles.Count > 0)
        {
            var read = byIds
                ? (await Task.WhenAll(titles.Select(t => t.Id!.Value).Chunk(Chunk).Select(c => StatesAsync(c, cancel)))).SelectMany(s => s)
                : await AllStatesAsync(titles.All(t => t.Kind == ItemKind.Movie) ? AnyItemKind.Movie : null, cancel);
            var byId = read.Where(s => s.ItemId is not null).GroupBy(s => s.ItemId!.Value).ToDictionary(g => g.Key, g => g.First());
            foreach (var t in titles)
                marks[t.Id!.Value] = byId.TryGetValue(t.Id!.Value, out var s) ? Mark.Of(s, t) : Mark.None;
        }

        if (shows.Count > 0)
        {
            var read = byIds
                ? (await Task.WhenAll(shows.Select(t => t.Id!.Value).Chunk(Chunk).Select(c => ProgressAsync(c, cancel)))).SelectMany(s => s)
                : await AllProgressAsync(cancel);
            var byId = read.Where(p => p.ShowId is not null).GroupBy(p => p.ShowId!.Value).ToDictionary(g => g.Key, g => g.First());
            foreach (var t in shows)
                marks[t.Id!.Value] = byId.TryGetValue(t.Id!.Value, out var p) ? Mark.Of(p) : Mark.Nothing;
        }

        foreach (var group in seasons.GroupBy(s => s.ShowId ?? s.ParentId))
        {
            ShowProgress? show = null;
            if (group.Key is { } showId)
                try
                {
                    show = await signedIn.Api.Profiles[Profile].ShowProgress[showId].GetAsync(cancellationToken: cancel);
                }
                catch (ApiFailure f) when (f.NotFound)
                {
                }
            foreach (var s in group)
                marks[s.Id!.Value] = show?.SeasonProgress?.FirstOrDefault(p => p.SeasonId == s.Id) is { } p
                    ? new Mark(p.WatchStep ?? WatchSteps.Watched, Unwatched: p.Unwatched ?? 0)
                    : Mark.Nothing;
        }
        return marks;
    }

    /// <summary>Every state of the profile (of one kind where the server filters by kind), most recently played first.</summary>
    public async Task<List<WatchState>> AllStatesAsync(AnyItemKind? kind, CancellationToken cancel)
    {
        if (!Filters && states is not null) return states;
        var read = await Pages.AllAsync<WatchState>(async offset =>
        {
            var page = await signedIn.Api.Profiles[Profile].WatchState.GetAsync(q =>
            {
                q.QueryParameters.Limit = Limit;
                q.QueryParameters.Offset = offset;
                if (Filters) q.QueryParameters.Kind = kind;
            }, cancel);
            return (page?.Items, page?.NextOffset);
        }, cancel);
        if (!Filters) states = read;
        return read;
    }

    public async Task<List<ShowProgress>> AllProgressAsync(CancellationToken cancel) =>
        progress ??= await Pages.AllAsync<ShowProgress>(async offset =>
        {
            var page = await signedIn.Api.Profiles[Profile].ShowProgress.GetAsync(q =>
            {
                q.QueryParameters.Limit = Limit;
                q.QueryParameters.Offset = offset;
            }, cancel);
            return (page?.Items, page?.NextOffset);
        }, cancel);

    private async Task<List<WatchState>> StatesAsync(Guid[] ids, CancellationToken cancel) =>
        (await signedIn.Api.Profiles[Profile].WatchState.GetAsync(q =>
        {
            q.QueryParameters.ItemIds = ids.Select(i => (Guid?)i).ToArray();
            q.QueryParameters.Limit = Limit;
        }, cancel))?.Items ?? [];

    private async Task<List<ShowProgress>> ProgressAsync(Guid[] ids, CancellationToken cancel) =>
        (await signedIn.Api.Profiles[Profile].ShowProgress.GetAsync(q =>
        {
            q.QueryParameters.ShowIds = ids.Select(i => (Guid?)i).ToArray();
            q.QueryParameters.Limit = Limit;
        }, cancel))?.Items ?? [];
}

internal static class Reads
{
    /// <summary>The answer, or null where the server says it has none (404).</summary>
    public static async Task<T?> OrNoneAsync<T>(this Task<T?> read) where T : class
    {
        try
        {
            return await read;
        }
        catch (ApiFailure f) when (f.NotFound)
        {
            return null;
        }
    }
}
