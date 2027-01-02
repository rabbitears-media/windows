using Microsoft.Kiota.Abstractions;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Sync;

/// <summary>
/// Moves of a profile's place in a playlist or a collection, each applied to the replica's anchor as
/// the server stores it and queued for replay with the action's instant; a move over an anchor that
/// changed later is dropped, as on the server.
/// </summary>
public static class ContainerProgressActions
{
    /// <summary>putPlaylistProgress: landing is the row a skip moves to, null past the last.</summary>
    public static Task MovePlaylistProgressAsync(this ActionQueue queue, Guid profileId, Guid playlist, int index, Guid itemId,
        bool restart = false, bool skip = false, (int Seq, Guid Item)? landing = null) =>
        Move(queue, profileId, "putPlaylistProgress", "playlist_progress", "playlist_id", playlist,
            body => queue.Api.Profiles[profileId].Playlists[playlist].Progress.ToPutRequestInformation(body), index, itemId, restart, skip, landing);

    /// <summary>deletePlaylistProgress: clears the place, unless it changed later; for a server with show-runs, the current item's resume position too (Dismiss).</summary>
    public static Task ClearPlaylistProgressAsync(this ActionQueue queue, Guid profileId, Guid playlist) =>
        Clear(queue, profileId, "deletePlaylistProgress", "playlist_progress", "playlist_id", playlist,
            (at, position) => queue.Api.Profiles[profileId].Playlists[playlist].Progress.ToDeleteRequestInformation(q =>
            {
                q.QueryParameters.At = at;
                if (position) q.QueryParameters.ClearPosition = true;
            }));

    /// <summary>putCollectionProgress: landing is the row a skip moves to, null past the last.</summary>
    public static Task MoveCollectionProgressAsync(this ActionQueue queue, Guid profileId, Guid collection, int index, Guid itemId,
        bool restart = false, bool skip = false, (int Seq, Guid Item)? landing = null) =>
        Move(queue, profileId, "putCollectionProgress", "collection_progress", "collection_id", collection,
            body => queue.Api.Profiles[profileId].Collections[collection].Progress.ToPutRequestInformation(body), index, itemId, restart, skip, landing);

    /// <summary>deleteCollectionProgress: clears the place, unless it changed later; for a server with show-runs, the current item's resume position too (Dismiss).</summary>
    public static Task ClearCollectionProgressAsync(this ActionQueue queue, Guid profileId, Guid collection) =>
        Clear(queue, profileId, "deleteCollectionProgress", "collection_progress", "collection_id", collection,
            (at, position) => queue.Api.Profiles[profileId].Collections[collection].Progress.ToDeleteRequestInformation(q =>
            {
                q.QueryParameters.At = at;
                if (position) q.QueryParameters.ClearPosition = true;
            }));

    private static Task Move(ActionQueue queue, Guid profileId, string operation, string table, string column, Guid container,
        Func<ContainerProgressInput, RequestInformation> put, int index, Guid itemId, bool restart, bool skip, (int Seq, Guid Item)? landing)
    {
        var (seq, item) = skip ? (landing?.Seq ?? index + 1, landing?.Item) : (index, (Guid?)itemId);
        return queue.ActAsync(profileId, operation,
            at => put(new ContainerProgressInput { Index = index, ItemId = itemId, Restart = restart, Skip = skip, At = at }),
            [ActionQueue.Touch(table, profileId, container)],
            (db, at) =>
            {
                var ms = at.ToUnixTimeMilliseconds();
                var stored = db.Rows($"SELECT started_at, changed_at FROM {table} WHERE account_id = ?1 AND {column} = ?2",
                    r => (Started: ReplicaRows.Long(r, "started_at"), Changed: r.GetInt64(1)), profileId, container);
                if (stored.Count > 0 && stored[0].Changed > ms) return;
                var run = restart || stored.Count == 0 ? ms : stored[0].Started;
                db.Execute($"""
                    INSERT OR REPLACE INTO {table} (account_id, {column}, item_id, seq, started_at, changed_at)
                    VALUES (?1, ?2, ?3, ?4, ?5, ?6)
                    """, profileId, container, item, seq, run, ms);
            });
    }

    private static async Task Clear(ActionQueue queue, Guid profileId, string operation, string table, string column, Guid container,
        Func<DateTimeOffset, bool, RequestInformation> delete)
    {
        var position = queue.Lists(ServerFeatures.ShowRuns);
        var current = position ? await queue.Replica.ReadAsync(db => Runs.CurrentItem(db, profileId, table, container)).ConfigureAwait(false) : null;
        await queue.ActAsync(profileId, operation, at => delete(at, position),
            [ActionQueue.Touch(table, profileId, container), .. current is { } item ? [ActionQueue.Touch("watch_state", profileId, item)] : Array.Empty<SyncTouched>()],
            (db, at) =>
            {
                var ms = at.ToUnixTimeMilliseconds();
                if (current is { } item && db.Long($"SELECT 1 FROM {table} WHERE account_id = ?1 AND {column} = ?2 AND changed_at <= ?3", profileId, container, ms) is not null)
                    Runs.ClearPositions(db, profileId, [item], ms);
                db.Execute($"DELETE FROM {table} WHERE account_id = ?1 AND {column} = ?2 AND changed_at <= ?3", profileId, container, ms);
            }).ConfigureAwait(false);
    }
}
