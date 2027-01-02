using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Sync;

/// <summary>A watch write refused here, before it is queued, as the server would answer it.</summary>
public sealed class WatchRefusalException(string message) : Exception(message)
{
    /// <summary>An item the profile may not open, which the server answers as not found.</summary>
    internal static WatchRefusalException NotFound => new("That title is no longer available.");

    /// <summary>A kind the server does not mark, which it answers as invalid.</summary>
    internal static WatchRefusalException NotWatchable => new("Only movies, shows, seasons, episodes, channels and videos are watched.");
}

/// <summary>
/// Watch-state writes, each applied to the replica as the server's watch-state repository stores
/// it and queued for replay. A write over a state that changed later than it is dropped, as on the
/// server.
/// </summary>
public static class WatchActions
{
    /// <summary>
    /// putWatchState without a position: marks the item watched or unwatched, counting a play when
    /// it becomes watched, with no resume point, in the default edition.
    /// </summary>
    public static async Task PutWatchStateAsync(this ActionQueue queue, bool watched, Guid item, Guid profileId)
    {
        var runs = await RunsAtAsync(queue, profileId, watched, [item]).ConfigureAwait(false);
        await queue.ActAsync(profileId, "putWatchState",
            at => queue.Api.Profiles[profileId].WatchState[item].ToPutRequestInformation(new WatchStateInput { Watched = watched, At = at }),
            [ActionQueue.Touch("watch_state", profileId, item), .. Touched(profileId, runs)],
            (db, at) =>
            {
                object?[] args = [profileId, item, watched, at.ToUnixTimeMilliseconds()];
                db.Execute($"""
                    UPDATE watch_state SET position_ms = 0, watched = ?3, play_count = play_count + (?3 AND NOT watched),
                        last_played_at = ?4, changed_at = ?4, edition_id = {DefaultEdition("?2")}
                    WHERE account_id = ?1 AND item_id = ?2 AND changed_at <= ?4
                    """, args);
                db.Execute($"""
                    INSERT OR IGNORE INTO watch_state (account_id, item_id, position_ms, watched, play_count, last_played_at, changed_at, edition_id)
                    VALUES (?1, ?2, 0, ?3, ?3, ?4, ?4, {DefaultEdition("?2")})
                    """, args);
                if (runs.Count > 0) Runs.MoveOn(db, profileId, [item], at.ToUnixTimeMilliseconds());
            }).ConfigureAwait(false);
    }

    /// <summary>The runs at items that a mark of them by hand moves on, for a server with show-runs; none for an unwatched mark or any other server.</summary>
    private static async Task<List<(string Table, Guid Container)>> RunsAtAsync(ActionQueue queue, Guid profileId, bool watched, IReadOnlyCollection<Guid> items) =>
        watched && queue.Lists(ServerFeatures.ShowRuns) ? await queue.Replica.ReadAsync(db => Runs.At(db, profileId, items)).ConfigureAwait(false) : [];

    private static IEnumerable<SyncTouched> Touched(Guid profileId, IEnumerable<(string Table, Guid Container)> runs) =>
        runs.Select(r => ActionQueue.Touch(r.Table, profileId, r.Container));

    /// <summary>watchstate.MinResumeMs: a position under it is stored as 0.</summary>
    internal const long MinResumeMs = 5000;

    /// <summary>
    /// putWatchState with a position, as a title played from its file reports where the profile
    /// left it: watched as given, counting a play when it becomes watched, resuming at positionMs in
    /// edition, else the default one. A position under <see cref="MinResumeMs"/> is no resume point.
    /// The item's state still unsent is dropped when it is the last action queued on the item's
    /// watch state and has the same watched: the server ends the same with the newer one alone,
    /// play count included. Every putWatchState queued carries a position, a mark's 0.
    /// </summary>
    public static async Task PutWatchStateAsync(this ActionQueue queue, bool watched, long positionMs, Guid? edition, Guid item, Guid profileId)
    {
        var position = positionMs < MinResumeMs ? 0 : positionMs;
        // An unwatched episode played for 5 s puts its show's run at it.
        var show = !watched && position > 0 && queue.Lists(ServerFeatures.ShowRuns)
            ? await queue.Replica.ReadAsync(db => Runs.ShowOf(db, item)).ConfigureAwait(false) : null;
        await queue.ActAsync(profileId, "putWatchState",
            at => queue.Api.Profiles[profileId].WatchState[item].ToPutRequestInformation(
                new WatchStateInput { Watched = watched, PositionMs = position, EditionId = edition, At = at }),
            [ActionQueue.Touch("watch_state", profileId, item), .. show is { } s ? [ActionQueue.Touch("show_progress", profileId, s)] : Array.Empty<SyncTouched>()],
            (db, at) =>
            {
                if (db.Long("""
                    SELECT seq FROM queue.action
                    WHERE seq = (SELECT max(action) FROM queue.action_touch WHERE table_name = 'watch_state' AND key1 = ?1 AND key2 = ?2)
                        AND operation_id = 'putWatchState' AND json_extract(CAST(body AS TEXT), '$.watched') = ?3
                    """, profileId.ToString(), item.ToString(), watched) is { } unsent)
                    db.Execute("DELETE FROM queue.action_touch WHERE action = ?1; DELETE FROM queue.action WHERE seq = ?1", unsent);
                object?[] args = [profileId, item, position, watched, at.ToUnixTimeMilliseconds(), edition];
                db.Execute($"""
                    UPDATE watch_state SET position_ms = ?3, watched = ?4, play_count = play_count + (?4 AND NOT watched),
                        last_played_at = ?5, changed_at = ?5, edition_id = COALESCE(?6, {DefaultEdition("?2")})
                    WHERE account_id = ?1 AND item_id = ?2 AND changed_at <= ?5
                    """, args);
                db.Execute($"""
                    INSERT OR IGNORE INTO watch_state (account_id, item_id, position_ms, watched, play_count, last_played_at, changed_at, edition_id)
                    VALUES (?1, ?2, ?3, ?4, ?4, ?5, ?5, COALESCE(?6, {DefaultEdition("?2")}))
                    """, args);
                if (show is { } runShow) Runs.Start(db, profileId, runShow, item, at.ToUnixTimeMilliseconds());
            }).ConfigureAwait(false);
    }

    /// <summary>
    /// recordPlay: counts one finished play of edition, else the default one, that ended at ended,
    /// for a play the server did not stream. The count only adds and lastPlayedAt goes to the later
    /// play; over a state that changed no later, the item is watched from the start of that edition.
    /// </summary>
    public static async Task RecordPlayAsync(this ActionQueue queue, Guid item, Guid? edition, DateTimeOffset ended, Guid profileId)
    {
        // A finished play of an unwatched episode puts its show's run at it, then every run at it moves on.
        var (show, runs) = queue.Lists(ServerFeatures.ShowRuns)
            ? await queue.Replica.ReadAsync(db => (Runs.ShowOf(db, item), Runs.At(db, profileId, [item]))).ConfigureAwait(false) : (null, []);
        await queue.ActAsync(profileId, "recordPlay",
            _ => queue.Api.Profiles[profileId].WatchState[item].Plays.ToPostRequestInformation(new PlayInput { At = ended, EditionId = edition }),
            [ActionQueue.Touch("watch_state", profileId, item), .. show is { } s ? [ActionQueue.Touch("show_progress", profileId, s)] : Array.Empty<SyncTouched>(), .. Touched(profileId, runs)],
            (db, at) =>
            {
                // The server takes a time ahead of its own as now.
                object?[] args = [profileId, item, Math.Min(ended.ToUnixTimeMilliseconds(), at.ToUnixTimeMilliseconds()), edition];
                var unwatched = db.Long("SELECT watched FROM watch_state WHERE account_id = ?1 AND item_id = ?2", profileId, item) != 1;
                db.Execute($"""
                    UPDATE watch_state SET play_count = play_count + 1, last_played_at = MAX(COALESCE(last_played_at, 0), ?3),
                        watched = CASE WHEN changed_at <= ?3 THEN 1 ELSE watched END,
                        position_ms = CASE WHEN changed_at <= ?3 THEN 0 ELSE position_ms END,
                        edition_id = CASE WHEN changed_at <= ?3 THEN COALESCE(?4, {DefaultEdition("?2")}) ELSE edition_id END,
                        changed_at = MAX(changed_at, ?3)
                    WHERE account_id = ?1 AND item_id = ?2
                    """, args);
                db.Execute($"""
                    INSERT OR IGNORE INTO watch_state (account_id, item_id, position_ms, watched, play_count, last_played_at, changed_at, edition_id)
                    VALUES (?1, ?2, 0, 1, 1, ?3, ?3, COALESCE(?4, {DefaultEdition("?2")}))
                    """, args);
                var ms = (long)args[2]!;
                if (unwatched && show is { } runShow) Runs.Start(db, profileId, runShow, item, ms);
                if (show is not null || runs.Count > 0) Runs.MoveOn(db, profileId, [item], ms);
            }).ConfigureAwait(false);
    }

    /// <summary>
    /// putWatchStates: marks a selection with no position, a show or season as each episode of it
    /// the profile may open and a channel as each of its videos. The episodes and videos are sent
    /// themselves, in as many actions as the call's item limit needs. Nothing is queued when the
    /// profile may not open an item or it is of a kind not watched
    /// (<see cref="WatchRefusalException"/>). Answers the movies, episodes and videos marked.
    /// </summary>
    public static async Task<List<Guid>> PutWatchStatesAsync(this ActionQueue queue, bool watched, IReadOnlyList<Guid> items, Guid profileId)
    {
        var targets = await queue.Replica.ReadAsync(db => Targets(db, items, profileId)).ConfigureAwait(false);
        foreach (var chunk in targets.Chunk(ActionQueue.ItemsLimit))
        {
            var runs = await RunsAtAsync(queue, profileId, watched, chunk).ConfigureAwait(false);
            await queue.ActAsync(profileId, "putWatchStates",
                at => queue.Api.Profiles[profileId].WatchState.Batch.ToPutRequestInformation(
                    new WatchStateBatchInput { ItemIds = [.. chunk.Select(id => (Guid?)id)], Watched = watched, At = at }),
                [.. chunk.Select(id => ActionQueue.Touch("watch_state", profileId, id)), .. Touched(profileId, runs)],
                (db, at) =>
                {
                    Mark(db, profileId, chunk, watched, at);
                    if (runs.Count > 0) Runs.MoveOn(db, profileId, chunk, at.ToUnixTimeMilliseconds());
                }).ConfigureAwait(false);
        }
        return targets;
    }

    /// <summary>watchstate.Mark(watched, 0) of each item, as the server saves it: a play counted when it becomes watched, and a state that changed later left alone.</summary>
    internal static void Mark(SqliteConnection db, Guid profileId, IEnumerable<Guid> items, bool watched, DateTimeOffset at)
    {
        foreach (var item in items)
        {
            object?[] args = [profileId, item, watched, at.ToUnixTimeMilliseconds()];
            db.Execute("""
                UPDATE watch_state SET position_ms = 0, watched = ?3, play_count = play_count + (?3 AND NOT watched),
                    last_played_at = ?4, changed_at = ?4
                WHERE account_id = ?1 AND item_id = ?2 AND changed_at <= ?4
                """, args);
            db.Execute("""
                INSERT OR IGNORE INTO watch_state (account_id, item_id, position_ms, watched, play_count, last_played_at, changed_at, edition_id)
                VALUES (?1, ?2, 0, ?3, ?3, ?4, ?4, NULL)
                """, args);
        }
    }

    /// <summary>
    /// dismissWatchState: takes the item out of progress, keeping watched, plays and the cut, unless its state changed later or is not in progress.
    /// For a server with show-runs it also ends every run whose current item this is, in progress or not.
    /// </summary>
    public static async Task DismissWatchStateAsync(this ActionQueue queue, Guid item, Guid profileId)
    {
        var ends = queue.Lists(ServerFeatures.ShowRuns);
        var runs = ends ? await queue.Replica.ReadAsync(db => Runs.At(db, profileId, [item])).ConfigureAwait(false) : [];
        await queue.ActAsync(profileId, "dismissWatchState",
            at => queue.Api.Profiles[profileId].WatchState[item].Position.ToDeleteRequestInformation(q =>
            {
                q.QueryParameters.At = at;
                if (ends) q.QueryParameters.EndRuns = true;
            }),
            [ActionQueue.Touch("watch_state", profileId, item), .. Touched(profileId, runs)],
            (db, at) =>
            {
                Runs.ClearPositions(db, profileId, [item], at.ToUnixTimeMilliseconds());
                Runs.End(db, profileId, runs, at.ToUnixTimeMilliseconds());
            }).ConfigureAwait(false);
    }

    /// <summary>
    /// edition.DefaultOf: the item's first untagged edition with a file on disk, else the first with
    /// one, else the same among those with files; NULL when none has a file.
    /// </summary>
    internal static string DefaultEdition(string item) => $"""
        (SELECT de.id FROM edition de WHERE de.item_id = {item}
            AND EXISTS (SELECT 1 FROM edition_file def WHERE def.edition_id = de.id)
            ORDER BY NOT EXISTS (SELECT 1 FROM edition_file dp JOIN media_file dpf ON dpf.id = dp.media_file_id
                WHERE dp.edition_id = de.id AND dpf.missing_at IS NULL), de.tag IS NOT NULL, de.id LIMIT 1)
        """;

    /// <summary>The movies, episodes and videos a putWatchStates selection marks, each once, in order.</summary>
    private static List<Guid> Targets(SqliteConnection db, IReadOnlyList<Guid> items, Guid profile)
    {
        var targets = new List<Guid>();
        foreach (var id in items)
        {
            var kind = db.Text($"SELECT kind FROM item i WHERE i.id = ?2 AND {ReplicaRows.Seen("i.id")}", profile, id) ?? throw WatchRefusalException.NotFound;
            List<Guid> Ids(string sql) => db.Rows(sql, r => Sql.Id((byte[])r.GetValue(0)), profile, id);
            targets.AddRange(kind switch
            {
                "movie" or "episode" or "video" => [id],
                "show" => Ids($"""
                    SELECT e.id FROM item e JOIN item s ON s.id = e.parent_id
                    WHERE s.parent_id = ?2 AND e.kind = 'episode' AND {ReplicaRows.Seen("e.id")} ORDER BY s.season_number, e.episode_number
                    """),
                "season" => Ids($"SELECT i.id FROM item i WHERE i.parent_id = ?2 AND i.kind = 'episode' AND {ReplicaRows.Seen("i.id")} ORDER BY {ReplicaRows.TitleOrder}"),
                // Every video of it, as the server marks them whoever sees them.
                "channel" => db.Rows("SELECT id FROM item WHERE parent_id = ?1 AND kind = 'video' ORDER BY id", r => Sql.Id((byte[])r.GetValue(0)), id),
                _ => throw WatchRefusalException.NotWatchable,
            });
        }
        return [.. targets.Distinct()];
    }
}
