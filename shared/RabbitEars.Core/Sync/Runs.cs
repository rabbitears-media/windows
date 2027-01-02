using Microsoft.Data.Sqlite;

namespace RabbitEars.Core.Sync;

/// <summary>
/// A profile's runs of shows, playlists and collections in the replica, read and moved as the server
/// moves them, so a change made offline shows at once: the server's rows come back by sync.
/// </summary>
internal static class Runs
{
    /// <summary>The seq of a complete run of a show, past every play order.</summary>
    internal const long Ended = 2147483647;

    /// <summary>A run's table and its container's column, by the table.</summary>
    private static readonly (string Table, string Column)[] Tables =
        [("show_progress", "show_id"), ("playlist_progress", "playlist_id"), ("collection_progress", "collection_id")];

    /// <summary>An episode of a show's run order: the specials (season 0 or none) only in a show with no others.</summary>
    internal readonly record struct Step(Guid Id, bool Gone);

    /// <summary>The episodes of show the profile may open in its run's play order.</summary>
    internal static List<Step> Order(SqliteConnection db, Guid profile, Guid show)
    {
        var rows = db.Rows($"""
            SELECT item.id, se.season_number, {ReplicaRows.Unavailable("item.id")} AS gone
            FROM item JOIN item se ON se.id = item.parent_id
            WHERE +item.kind = 'episode' AND +se.kind = 'season' AND se.parent_id = ?2 AND {ReplicaRows.Seen("item.id")}
            ORDER BY {CatalogRows.EpisodeOrder}
            """, r => (Step: new Step(ReplicaRows.Id(r, "id")!.Value, ReplicaRows.Long(r, "gone") == 1), Number: ReplicaRows.Long(r, "season_number")), profile, show);
        return [.. (rows.Any(r => r.Number is not (null or 0)) ? rows.Where(r => r.Number is not (null or 0)) : rows).Select(r => r.Step)];
    }

    /// <summary>
    /// The episode a run is at: the first with a file on disk from the index of its item in order,
    /// else from its seq; null past the last.
    /// </summary>
    internal static Guid? Current(IReadOnlyList<Step> order, (Guid? Item, long Seq) run)
    {
        var at = run.Item is { } item && order.ToList().FindIndex(e => e.Id == item) is >= 0 and var found ? found : run.Seq;
        return order.Skip((int)Math.Min(at, order.Count)).Where(e => !e.Gone).Select(e => (Guid?)e.Id).FirstOrDefault();
    }

    internal static (Guid? Item, long Seq)? Run(SqliteConnection db, Guid profile, string table, string column, Guid container) =>
        db.Rows($"SELECT item_id, seq FROM {table} WHERE account_id = ?1 AND {column} = ?2",
            r => ((Guid? Item, long Seq)?)(ReplicaRows.Id(r, "item_id"), ReplicaRows.Long(r, "seq") ?? 0), profile, container).FirstOrDefault();

    /// <summary>The show an episode belongs to; null for anything else.</summary>
    internal static Guid? ShowOf(SqliteConnection db, Guid item) =>
        db.Rows("SELECT se.parent_id FROM item e JOIN item se ON se.id = e.parent_id WHERE e.id = ?1 AND e.kind = 'episode'",
            r => ReplicaRows.Id(r, "parent_id"), item).FirstOrDefault();

    /// <summary>The profile's runs whose current item is one of items, as (table, container).</summary>
    internal static List<(string Table, Guid Container)> At(SqliteConnection db, Guid profile, IReadOnlyCollection<Guid> items)
    {
        var found = new List<(string, Guid)>();
        var shows = db.Rows($"""
            SELECT DISTINCT se.parent_id FROM item e JOIN item se ON se.id = e.parent_id
            WHERE e.kind = 'episode' AND {ReplicaRows.InIds("e.id", "?1")}
            """, r => ReplicaRows.Id(r, "parent_id")!.Value, ReplicaRows.Json(items));
        foreach (var show in shows)
            if (Run(db, profile, "show_progress", "show_id", show) is { } run && Current(Order(db, profile, show), run) is { } now && items.Contains(now))
                found.Add(("show_progress", show));
        foreach (var (table, column) in Tables.Skip(1))
            found.AddRange(db.Rows($"SELECT {column} FROM {table} WHERE account_id = ?1 AND {ReplicaRows.InIds("item_id", "?2")}",
                r => (table, ReplicaRows.Id(r, column)!.Value), profile, ReplicaRows.Json(items)));
        return found;
    }

    /// <summary>The item a run is at, for the position a Dismiss clears; null when complete or gone.</summary>
    internal static Guid? CurrentItem(SqliteConnection db, Guid profile, string table, Guid container)
    {
        var column = Tables.First(t => t.Table == table).Column;
        if (Run(db, profile, table, column, container) is not { } run) return null;
        return table == "show_progress" ? Current(Order(db, profile, container), run) : run.Item;
    }

    /// <summary>Ends each run of runs unless it changed later, as deleting its progress does.</summary>
    internal static void End(SqliteConnection db, Guid profile, IEnumerable<(string Table, Guid Container)> runs, long ms)
    {
        foreach (var (table, container) in runs)
            db.Execute($"DELETE FROM {table} WHERE account_id = ?1 AND {Tables.First(t => t.Table == table).Column} = ?2 AND changed_at <= ?3", profile, container, ms);
    }

    /// <summary>The position of each item cleared, as dismissing does: none that changed later or is not in progress.</summary>
    internal static void ClearPositions(SqliteConnection db, Guid profile, IEnumerable<Guid> items, long ms)
    {
        foreach (var item in items)
            db.Execute("UPDATE watch_state SET position_ms = 0, changed_at = ?3 WHERE account_id = ?1 AND item_id = ?2 AND position_ms > 0 AND changed_at <= ?3", profile, item, ms);
    }

    /// <summary>
    /// Puts the show's run at the episode, starting one when there is none or it is complete, unless
    /// it changed later; an episode outside the run's play order moves nothing.
    /// </summary>
    internal static void Start(SqliteConnection db, Guid profile, Guid show, Guid episode, long ms, bool restart = false)
    {
        var order = Order(db, profile, show);
        var index = order.FindIndex(e => e.Id == episode);
        if (index < 0) return;
        var stored = db.Rows("SELECT item_id, seq, started_at, changed_at FROM show_progress WHERE account_id = ?1 AND show_id = ?2",
            r => (Item: ReplicaRows.Id(r, "item_id"), Seq: ReplicaRows.Long(r, "seq") ?? 0, Started: ReplicaRows.Long(r, "started_at") ?? ms, Changed: ReplicaRows.Long(r, "changed_at") ?? 0), profile, show);
        if (stored.Count > 0 && stored[0].Changed > ms) return;
        var begin = restart || stored.Count == 0 || stored[0].Item is null ? ms : stored[0].Started;
        db.Execute("INSERT OR REPLACE INTO show_progress (account_id, show_id, item_id, seq, started_at, changed_at) VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
            profile, show, episode, index, begin, ms);
    }

    /// <summary>
    /// Moves each run whose current item is one of items to the first later row not among them and
    /// with a file, or ends it; one that changed later stays.
    /// </summary>
    internal static void MoveOn(SqliteConnection db, Guid profile, IReadOnlyCollection<Guid> items, long ms)
    {
        foreach (var (table, container) in At(db, profile, items))
        {
            var column = Tables.First(t => t.Table == table).Column;
            var run = Run(db, profile, table, column, container)!.Value;
            if (db.Long($"SELECT changed_at FROM {table} WHERE account_id = ?1 AND {column} = ?2", profile, container) > ms) continue;
            if (table == "show_progress")
            {
                var order = Order(db, profile, container);
                var at = order.FindIndex(e => e.Id == Current(order, run)!.Value);
                var next = order.FindIndex(at + 1, e => !e.Gone && !items.Contains(e.Id));
                db.Execute("UPDATE show_progress SET item_id = ?3, seq = ?4, changed_at = ?5 WHERE account_id = ?1 AND show_id = ?2",
                    profile, container, next < 0 ? null : order[next].Id, next < 0 ? Ended : next, ms);
                continue;
            }
            var rows = table == "playlist_progress"
                ? PlaylistRows.PlayOrder(db, profile, container).Select(r => (Item: r.ItemId!.Value, Entry: r.EntryId, Gone: r.Item?.Unavailable == true || r.Video?.Unavailable == true)).ToList()
                : CatalogRows.CollectionMovies(db, profile, container).Select(m => (Item: m.Id!.Value, Entry: (Guid?)null, Gone: m.Unavailable == true)).ToList();
            var from = run.Item is { } current ? rows.FindIndex(r => r.Item == current) : -1;
            if (from < 0) continue;
            var to = rows.FindIndex(from + 1, r => !r.Gone && !items.Contains(r.Item));
            var entry = table == "playlist_progress" ? ", entry_id = ?6" : "";
            object?[] args = [profile, container, to < 0 ? null : rows[to].Item, to < 0 ? rows.Count : to, ms, to < 0 ? null : rows[to].Entry];
            db.Execute($"UPDATE {table} SET item_id = ?3, seq = ?4, changed_at = ?5{entry} WHERE account_id = ?1 AND {column} = ?2", args[..(entry.Length > 0 ? 6 : 5)]);
        }
    }
}
