using Microsoft.Kiota.Abstractions;
using RabbitEars.Api.Models;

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

    /// <summary>deletePlaylistProgress: clears the place, unless it changed later.</summary>
    public static Task ClearPlaylistProgressAsync(this ActionQueue queue, Guid profileId, Guid playlist) =>
        Clear(queue, profileId, "deletePlaylistProgress", "playlist_progress", "playlist_id", playlist,
            at => queue.Api.Profiles[profileId].Playlists[playlist].Progress.ToDeleteRequestInformation(q => q.QueryParameters.At = at));

    /// <summary>putCollectionProgress: landing is the row a skip moves to, null past the last.</summary>
    public static Task MoveCollectionProgressAsync(this ActionQueue queue, Guid profileId, Guid collection, int index, Guid itemId,
        bool restart = false, bool skip = false, (int Seq, Guid Item)? landing = null) =>
        Move(queue, profileId, "putCollectionProgress", "collection_progress", "collection_id", collection,
            body => queue.Api.Profiles[profileId].Collections[collection].Progress.ToPutRequestInformation(body), index, itemId, restart, skip, landing);

    /// <summary>deleteCollectionProgress: clears the place, unless it changed later.</summary>
    public static Task ClearCollectionProgressAsync(this ActionQueue queue, Guid profileId, Guid collection) =>
        Clear(queue, profileId, "deleteCollectionProgress", "collection_progress", "collection_id", collection,
            at => queue.Api.Profiles[profileId].Collections[collection].Progress.ToDeleteRequestInformation(q => q.QueryParameters.At = at));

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

    private static Task Clear(ActionQueue queue, Guid profileId, string operation, string table, string column, Guid container,
        Func<DateTimeOffset, RequestInformation> delete) =>
        queue.ActAsync(profileId, operation, delete,
            [ActionQueue.Touch(table, profileId, container)],
            (db, at) => db.Execute($"DELETE FROM {table} WHERE account_id = ?1 AND {column} = ?2 AND changed_at <= ?3",
                profileId, container, at.ToUnixTimeMilliseconds()));
}
