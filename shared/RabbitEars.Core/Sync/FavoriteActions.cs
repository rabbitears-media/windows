namespace RabbitEars.Core.Sync;

/// <summary>
/// Stars, each applied to the replica as the server's favorite repository stores it and queued for
/// replay with the action's instant.
/// </summary>
public static class FavoriteActions
{
    /// <summary>putFavorite: a title, playlist or collection already starred keeps its first instant.</summary>
    public static async Task PutFavoriteAsync(this ActionQueue queue, Guid id, Guid profileId)
    {
        var (table, column) = await TableAsync(queue.Replica, id).ConfigureAwait(false);
        await queue.ActAsync(profileId, "putFavorite",
            at => queue.Api.Profiles[profileId].Favorites[id].ToPutRequestInformation(q => q.QueryParameters.At = at),
            [ActionQueue.Touch(table, profileId, id)],
            (db, at) => db.Execute($"INSERT OR IGNORE INTO {table} (account_id, {column}, created_at) VALUES (?1, ?2, ?3)",
                profileId, id, at.ToUnixTimeMilliseconds())).ConfigureAwait(false);
    }

    /// <summary>deleteFavorite: a star made later than the action stays.</summary>
    public static async Task DeleteFavoriteAsync(this ActionQueue queue, Guid id, Guid profileId)
    {
        var (table, column) = await TableAsync(queue.Replica, id).ConfigureAwait(false);
        await queue.ActAsync(profileId, "deleteFavorite",
            at => queue.Api.Profiles[profileId].Favorites[id].ToDeleteRequestInformation(q => q.QueryParameters.At = at),
            [ActionQueue.Touch(table, profileId, id)],
            (db, at) => db.Execute($"DELETE FROM {table} WHERE account_id = ?1 AND {column} = ?2 AND created_at <= ?3",
                profileId, id, at.ToUnixTimeMilliseconds())).ConfigureAwait(false);
    }

    /// <summary>The table a star on id lands in: a playlist's, a collection's, else an item's.</summary>
    private static Task<(string Table, string Column)> TableAsync(Replica replica, Guid id) =>
        replica.ReadAsync(db =>
            db.Long("SELECT 1 FROM playlist WHERE id = ?1", id) is not null ? ("favorite_playlist", "playlist_id")
            : db.Long("SELECT 1 FROM collection WHERE id = ?1", id) is not null ? ("favorite_collection", "collection_id")
            : ("favorite", "item_id"));
}
