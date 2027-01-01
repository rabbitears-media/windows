using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

/// <summary>
/// Moves of a profile's place in a collection, each applied to the replica's anchor as the server
/// stores it and queued for replay with the action's instant; a move over an anchor that changed
/// later is dropped, as on the server.
/// </summary>
public static class CollectionActions
{
    /// <summary>putCollectionProgress: landing is the row a skip moves to, null past the last.</summary>
    public static Task MoveCollectionProgressAsync(this ActionQueue queue, Guid profileId, Guid collection, int index, Guid itemId,
        bool restart = false, bool skip = false, (int Seq, Guid Item)? landing = null)
    {
        var (seq, item) = skip ? (landing?.Seq ?? index + 1, landing?.Item) : (index, (Guid?)itemId);
        return queue.ActAsync(profileId, "putCollectionProgress",
            at => queue.Api.Profiles[profileId].Collections[collection].Progress.ToPutRequestInformation(
                new ContainerProgressInput { Index = index, ItemId = itemId, Restart = restart, Skip = skip, At = at }),
            [ActionQueue.Touch("collection_progress", profileId, collection)],
            (db, at) =>
            {
                var ms = at.ToUnixTimeMilliseconds();
                var stored = db.Rows("SELECT started_at, changed_at FROM collection_progress WHERE account_id = ?1 AND collection_id = ?2",
                    r => (Started: ReplicaRows.Long(r, "started_at"), Changed: r.GetInt64(1)), profileId, collection);
                if (stored.Count > 0 && stored[0].Changed > ms) return;
                var run = restart || stored.Count == 0 ? ms : stored[0].Started;
                db.Execute("""
                    INSERT OR REPLACE INTO collection_progress (account_id, collection_id, item_id, seq, started_at, changed_at)
                    VALUES (?1, ?2, ?3, ?4, ?5, ?6)
                    """, profileId, collection, item, seq, run, ms);
            });
    }

    /// <summary>deleteCollectionProgress: clears the place, unless it changed later.</summary>
    public static Task ClearCollectionProgressAsync(this ActionQueue queue, Guid profileId, Guid collection) =>
        queue.ActAsync(profileId, "deleteCollectionProgress",
            at => queue.Api.Profiles[profileId].Collections[collection].Progress.ToDeleteRequestInformation(q => q.QueryParameters.At = at),
            [ActionQueue.Touch("collection_progress", profileId, collection)],
            (db, at) => db.Execute("DELETE FROM collection_progress WHERE account_id = ?1 AND collection_id = ?2 AND changed_at <= ?3",
                profileId, collection, at.ToUnixTimeMilliseconds()));
}
