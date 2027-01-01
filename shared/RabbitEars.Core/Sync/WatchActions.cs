using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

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
    public static Task PutWatchStateAsync(this ActionQueue queue, bool watched, Guid item, Guid profileId) =>
        queue.ActAsync(profileId, "putWatchState",
            at => queue.Api.Profiles[profileId].WatchState[item].ToPutRequestInformation(new WatchStateInput { Watched = watched, At = at }),
            [ActionQueue.Touch("watch_state", profileId, item)],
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
            });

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
}
