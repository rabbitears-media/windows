using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

/// <summary>A playlist write refused here, before it is queued, as the server would refuse it.</summary>
public sealed class PlaylistRefusalException(string message) : Exception(message)
{
    internal static PlaylistRefusalException Played => new("A station plays this playlist. Delete the station or give it another playlist first.");

    internal static PlaylistRefusalException WrongKind => new("The item does not belong in this kind of playlist.");
}

/// <summary>
/// Playlist writes, each applied to the replica as the server stores it and queued for replay. A
/// create carries its client id; an entry's place is a fractional-index rank.
/// </summary>
public static class PlaylistActions
{
    /// <summary>createPlaylist: the profile's new playlist under the client id.</summary>
    public static Task CreatePlaylistAsync(this ActionQueue queue, Guid profileId, Guid id, string name, PlaylistKind kind) =>
        queue.ActAsync(profileId, "createPlaylist",
            at => queue.Api.Profiles[profileId].Playlists.ToPostRequestInformation(new PlaylistInput { Id = id, Name = name, Kind = kind }),
            [ActionQueue.Touch("playlist", id)],
            (db, at) => db.Execute("""
                INSERT INTO playlist (id, account_id, owner_id, name, kind, station_owned, created_at, modified_at, created_by, modified_by)
                VALUES (?1, ?2, ?2, ?3, ?4, 0, ?5, ?5, ?2, ?2)
                """, id, profileId, name, PlaylistRows.Name(kind), at.ToUnixTimeMilliseconds()));

    /// <summary>replacePlaylist: renames the playlist.</summary>
    public static Task RenamePlaylistAsync(this ActionQueue queue, Guid profileId, Guid id, string name, PlaylistKind kind) =>
        queue.ActAsync(profileId, "replacePlaylist",
            at => queue.Api.Profiles[profileId].Playlists[id].ToPutRequestInformation(new PlaylistInput { Name = name, Kind = kind }),
            [ActionQueue.Touch("playlist", id)],
            (db, at) => db.Execute("UPDATE playlist SET name = ?1, kind = ?2, modified_at = ?3, modified_by = ?4 WHERE id = ?5",
                name, PlaylistRows.Name(kind), at.ToUnixTimeMilliseconds(), profileId, id));

    /// <summary>
    /// deletePlaylist: refused at once while one of the owner's stations plays it, as the server
    /// refuses. Its entries, shares and cover stay until the server's tombstones arrive: nothing
    /// reads them without their playlist, and a rejection restores the playlist with them.
    /// </summary>
    public static Task DeletePlaylistAsync(this ActionQueue queue, Guid profileId, Guid id) =>
        queue.ActAsync(profileId, "deletePlaylist",
            at => queue.Api.Profiles[profileId].Playlists[id].ToDeleteRequestInformation(),
            [ActionQueue.Touch("playlist", id)],
            (db, at) =>
            {
                if (db.Long("SELECT EXISTS (SELECT 1 FROM station s JOIN playlist p ON p.id = s.playlist_id WHERE p.id = ?1 AND s.owner_id = p.owner_id)", id) == 1)
                    throw PlaylistRefusalException.Played;
                db.Execute("DELETE FROM playlist WHERE id = ?1", id);
            });

    /// <summary>addPlaylistEntry: one entry, with its client id and the rank and edition the server is to write.</summary>
    public static Task AddPlaylistEntryAsync(this ActionQueue queue, Guid profileId, Guid playlist, PlaylistEntryInput entry) =>
        queue.ActAsync(profileId, "addPlaylistEntry",
            at => queue.Api.Profiles[profileId].Playlists[playlist].Entries.ToPostRequestInformation(entry),
            Touched([entry]),
            (db, at) => Insert(db, [entry], playlist, profileId, at));

    /// <summary>
    /// addPlaylistEntries: entries after the last in calls of at most <see cref="ActionQueue.ItemsLimit"/>;
    /// the server ranks each call's itself, after its last entry, as the ranks the entries hold
    /// already are.
    /// </summary>
    public static async Task AddPlaylistEntriesAsync(this ActionQueue queue, Guid profileId, Guid playlist, IReadOnlyList<PlaylistEntryInput> entries)
    {
        foreach (var chunk in entries.Chunk(ActionQueue.ItemsLimit))
            await queue.ActAsync(profileId, "addPlaylistEntries",
                at => queue.Api.Profiles[profileId].Playlists[playlist].Entries.Batch.ToPostRequestInformation(new PlaylistEntriesInput
                {
                    Entries = [.. chunk.Select(e => new PlaylistEntryInput { Id = e.Id, ItemId = e.ItemId, CollectionId = e.CollectionId, EditionId = e.EditionId })],
                }),
                Touched(chunk),
                (db, at) => Insert(db, chunk, playlist, profileId, at)).ConfigureAwait(false);
    }

    /// <summary>replacePlaylistEntry: gives the entry a rank, which places it among the others; the server keeps its edition.</summary>
    public static Task RankPlaylistEntryAsync(this ActionQueue queue, Guid profileId, Guid playlist, Guid entry, Guid? itemId, Guid? collectionId, string rank) =>
        queue.ActAsync(profileId, "replacePlaylistEntry",
            at => queue.Api.Profiles[profileId].Playlists[playlist].Entries[entry].ToPutRequestInformation(
                new PlaylistEntryInput { ItemId = itemId, CollectionId = collectionId, Rank = rank }),
            [ActionQueue.Touch("playlist_entry", entry)],
            (db, at) => db.Execute("UPDATE playlist_entry SET rank = ?1, modified_at = ?2, modified_by = ?3 WHERE id = ?4",
                rank, at.ToUnixTimeMilliseconds(), profileId, entry));

    /// <summary>removePlaylistEntry.</summary>
    public static Task RemovePlaylistEntryAsync(this ActionQueue queue, Guid profileId, Guid playlist, Guid entry) =>
        queue.ActAsync(profileId, "removePlaylistEntry",
            at => queue.Api.Profiles[profileId].Playlists[playlist].Entries[entry].ToDeleteRequestInformation(),
            [ActionQueue.Touch("playlist_entry", entry)],
            (db, at) => db.Execute("DELETE FROM playlist_entry WHERE id = ?1", entry));

    /// <summary>Creates, replaces or deletes the playlist's share with a profile, as from and to differ; null is none.</summary>
    public static Task SharePlaylistAsync(this ActionQueue queue, Guid profileId, Guid playlist, Guid account, PlaylistShareAccess? from, PlaylistShareAccess? to)
    {
        var shares = queue.Api.Profiles[profileId].Playlists[playlist].Shares;
        return (from, to) switch
        {
            (null, null) => Task.CompletedTask,
            (null, { } access) => Share(queue, profileId, "createPlaylistShare", at => shares.ToPostRequestInformation(new PlaylistShareInput { ProfileId = account, Access = access }),
                "playlist_share", "account_id", playlist, account, to),
            (_, { } access) => Share(queue, profileId, "replacePlaylistShare", at => shares[account].ToPutRequestInformation(new PlaylistShareChange { Access = access }),
                "playlist_share", "account_id", playlist, account, to),
            (_, null) => Share(queue, profileId, "deletePlaylistShare", at => shares[account].ToDeleteRequestInformation(), "playlist_share", "account_id", playlist, account, to),
        };
    }

    /// <summary>The same for everyone in a household.</summary>
    public static Task ShareHouseholdAsync(this ActionQueue queue, Guid profileId, Guid playlist, Guid household, PlaylistShareAccess? from, PlaylistShareAccess? to)
    {
        var shares = queue.Api.Profiles[profileId].Playlists[playlist].HouseholdShares;
        return (from, to) switch
        {
            (null, null) => Task.CompletedTask,
            (null, { } access) => Share(queue, profileId, "createPlaylistHouseholdShare", at => shares.ToPostRequestInformation(new PlaylistHouseholdShareInput { HouseholdId = household, Access = access }),
                "playlist_household_share", "household_id", playlist, household, to),
            (_, { } access) => Share(queue, profileId, "replacePlaylistHouseholdShare", at => shares[household].ToPutRequestInformation(new PlaylistShareChange { Access = access }),
                "playlist_household_share", "household_id", playlist, household, to),
            (_, null) => Share(queue, profileId, "deletePlaylistHouseholdShare", at => shares[household].ToDeleteRequestInformation(), "playlist_household_share", "household_id", playlist, household, to),
        };
    }

    /// <summary>putPlaylistProgress: moves the place. landing is the row a skip moves to, null past the last; a move over a place that changed later is dropped, as on the server.</summary>
    public static Task MovePlaylistProgressAsync(this ActionQueue queue, Guid profileId, Guid playlist, int index, Guid itemId, bool restart = false, bool skip = false, (int Seq, Guid Item)? landing = null)
    {
        var (seq, item) = skip ? (landing?.Seq ?? index + 1, landing?.Item) : (index, (Guid?)itemId);
        return queue.ActAsync(profileId, "putPlaylistProgress",
            at => queue.Api.Profiles[profileId].Playlists[playlist].Progress.ToPutRequestInformation(
                new ContainerProgressInput { Index = index, ItemId = itemId, Restart = restart, Skip = skip, At = at }),
            [ActionQueue.Touch("playlist_progress", profileId, playlist)],
            (db, at) =>
            {
                var ms = at.ToUnixTimeMilliseconds();
                var stored = db.Rows("SELECT started_at, changed_at FROM playlist_progress WHERE account_id = ?1 AND playlist_id = ?2",
                    r => (Started: ReplicaRows.Long(r, "started_at"), Changed: r.GetInt64(1)), profileId, playlist);
                if (stored.Count > 0 && stored[0].Changed > ms) return;
                var run = restart || stored.Count == 0 ? ms : stored[0].Started;
                db.Execute("""
                    INSERT OR REPLACE INTO playlist_progress (account_id, playlist_id, item_id, seq, started_at, changed_at)
                    VALUES (?1, ?2, ?3, ?4, ?5, ?6)
                    """, profileId, playlist, item, seq, run, ms);
            });
    }

    /// <summary>deletePlaylistProgress: clears the place, unless it changed later.</summary>
    public static Task ClearPlaylistProgressAsync(this ActionQueue queue, Guid profileId, Guid playlist) =>
        queue.ActAsync(profileId, "deletePlaylistProgress",
            at => queue.Api.Profiles[profileId].Playlists[playlist].Progress.ToDeleteRequestInformation(q => q.QueryParameters.At = at),
            [ActionQueue.Touch("playlist_progress", profileId, playlist)],
            (db, at) => db.Execute("DELETE FROM playlist_progress WHERE account_id = ?1 AND playlist_id = ?2 AND changed_at <= ?3",
                profileId, playlist, at.ToUnixTimeMilliseconds()));

    private static List<SyncTouched> Touched(IEnumerable<PlaylistEntryInput> entries) =>
        [.. entries.Select(e => e.Id).OfType<Guid>().Select(id => ActionQueue.Touch("playlist_entry", id))];

    private static void Insert(Microsoft.Data.Sqlite.SqliteConnection db, IEnumerable<PlaylistEntryInput> entries, Guid playlist, Guid profile, DateTimeOffset at)
    {
        foreach (var entry in entries)
            db.Execute("""
                INSERT INTO playlist_entry (id, playlist_id, item_id, collection_id, edition_id, rank, added_at, created_at, modified_at, created_by, modified_by)
                VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?7, ?7, ?8, ?8)
                """, entry.Id, playlist, entry.ItemId, entry.CollectionId, entry.EditionId, entry.Rank, at.ToUnixTimeMilliseconds(), profile);
    }

    private static Task Share(ActionQueue queue, Guid profileId, string operation, Func<DateTimeOffset, Microsoft.Kiota.Abstractions.RequestInformation> request,
        string table, string column, Guid playlist, Guid whom, PlaylistShareAccess? to) =>
        queue.ActAsync(profileId, operation, request, [ActionQueue.Touch(table, playlist, whom)], (db, at) =>
        {
            if (to is not { } access)
            {
                db.Execute($"DELETE FROM {table} WHERE playlist_id = ?1 AND {column} = ?2", playlist, whom);
                return;
            }
            var name = access.ToString().ToLowerInvariant();
            db.Execute($"UPDATE {table} SET access = ?1 WHERE playlist_id = ?2 AND {column} = ?3", name, playlist, whom);
            db.Execute($"INSERT OR IGNORE INTO {table} (playlist_id, {column}, access, created_at) VALUES (?1, ?2, ?3, ?4)", playlist, whom, name, at.ToUnixTimeMilliseconds());
        });
}
