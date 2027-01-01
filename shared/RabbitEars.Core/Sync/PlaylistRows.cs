using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Sync;

/// <summary>
/// Playlists, their entries and play order as the server answers them to the active profile, read
/// from the replica. Every read binds the profile at ?1; a playlist read binds its id at ?2. Totals
/// count only the play order's rows the profile browses, as the server's visible clause does.
/// </summary>
internal static class PlaylistRows
{
    private static string Seen(string id) => ReplicaRows.Browsed(id);

    private const string Listed = "(SELECT playlist_id FROM profile_playlist WHERE account_id = ?1)";

    private const string Reached = $"p.id = ?2 AND (p.owner_id = ?1 OR p.id IN {Listed})";

    private const string ReleaseOrder = """
        COALESCE((SELECT md.release_date FROM shown_metadata md WHERE md.item_id = item.id), CAST(item.parsed_year AS TEXT)) IS NULL,
            COALESCE((SELECT md.release_date FROM shown_metadata md WHERE md.item_id = item.id), CAST(item.parsed_year AS TEXT)),
        """;

    /// <summary>
    /// The play order of the playlists `entries` keeps, before any profile's visibility, as columns
    /// `playlist_id`, `seq` (from 0 in each playlist), `entry_id`, `item_id`, `edition_id` and
    /// `runtime_ms`: a movie, episode, song or video plays itself in its entry's edition, else its
    /// default; a channel its videos oldest first; a show or season its episodes; an album its
    /// songs; an artist its albums' songs, newest album first, then the songs it performs on
    /// others'; a collection its movies by release. A row whose edition has no file is left out.
    /// `entries` filters each branch's `playlist_entry e`, so the index on playlist_id serves it.
    /// </summary>
    internal static string Order(string entries) => $"""
        (WITH x AS (
            SELECT e.id AS entry_id, e.rank AS pos, i.id AS item_id,
                COALESCE(e.edition_id, {WatchActions.DefaultEdition("i.id")}) AS edition_id,
                0 AS k1, 0 AS k2, '' AS k3, 0 AS k4, 0 AS k5, 0 AS k6, 0 AS k7, '' AS k8
            FROM playlist_entry e CROSS JOIN item i ON i.id = e.item_id
            WHERE {entries} AND i.kind IN ('movie', 'episode', 'song', 'video')
            UNION ALL
            SELECT e.id, e.rank, v.id, {WatchActions.DefaultEdition("v.id")}, yv.published_at IS NULL,
                COALESCE(yv.published_at, 0), '', v.added_at, 0, 0, 0, ''
            FROM playlist_entry e CROSS JOIN item v ON v.parent_id = e.item_id AND v.kind = 'video'
                LEFT JOIN item_metadata yv ON yv.item_id = v.id
            WHERE {entries}
            UNION ALL
            SELECT e.id, e.rank, ep.id, {WatchActions.DefaultEdition("ep.id")}, COALESCE(se.season_number, 0) = 0,
                se.season_number, '', se.id, 0, 0, ep.episode_number, ''
            FROM playlist_entry e CROSS JOIN item se ON se.parent_id = e.item_id AND se.kind = 'season'
                CROSS JOIN item ep ON ep.parent_id = se.id AND ep.kind = 'episode'
            WHERE {entries}
            UNION ALL
            SELECT e.id, e.rank, ep.id, {WatchActions.DefaultEdition("ep.id")}, 0, 0, '', 0, 0, 0,
                ep.episode_number, ''
            FROM playlist_entry e CROSS JOIN item ep ON ep.parent_id = e.item_id AND ep.kind = 'episode'
            WHERE {entries}
            UNION ALL
            SELECT e.id, e.rank, s.id, {WatchActions.DefaultEdition("s.id")}, 0, 0, '', 0, COALESCE(s.disc_number, 1),
                s.track_number IS NULL, s.track_number, COALESCE(s.sort_title, s.parsed_title)
            FROM playlist_entry e CROSS JOIN item s ON s.parent_id = e.item_id AND s.kind = 'song'
            WHERE {entries}
            UNION ALL
            SELECT e.id, e.rank, s.id, {WatchActions.DefaultEdition("s.id")}, al.parsed_year IS NULL, -al.parsed_year,
                COALESCE(al.sort_title, al.parsed_title), al.id, COALESCE(s.disc_number, 1), s.track_number IS NULL,
                s.track_number, COALESCE(s.sort_title, s.parsed_title)
            FROM playlist_entry e CROSS JOIN item al ON al.parent_id = e.item_id AND al.kind = 'album'
                CROSS JOIN item s ON s.parent_id = al.id AND s.kind = 'song'
            WHERE {entries}
            UNION ALL
            SELECT e.id, e.rank, s.id, {WatchActions.DefaultEdition("s.id")}, al.parsed_year IS NULL, -al.parsed_year,
                COALESCE(al.sort_title, al.parsed_title), al.id, COALESCE(s.disc_number, 1), s.track_number IS NULL,
                s.track_number, COALESCE(s.sort_title, s.parsed_title)
            FROM playlist_entry e CROSS JOIN item s ON s.artist_id = e.item_id AND +s.kind = 'song'
                CROSS JOIN item al ON al.id = s.parent_id AND al.parent_id != e.item_id
            WHERE {entries}
            UNION ALL
            SELECT e.id, e.rank, item.id, {WatchActions.DefaultEdition("item.id")}, 0, 0,
                COALESCE((SELECT md.release_date FROM shown_metadata md WHERE md.item_id = item.id),
                    CAST(item.parsed_year AS TEXT), '~'), 0, 0, 0, 0, item.sort_title
            FROM playlist_entry e CROSS JOIN collection_movie cm ON cm.collection_id = e.collection_id
                CROSS JOIN item ON item.id = cm.item_id
            WHERE {entries})
        SELECT pe.playlist_id,
            ROW_NUMBER() OVER (PARTITION BY pe.playlist_id ORDER BY x.pos, x.entry_id, x.k1, x.k2,
                x.k3 COLLATE NOCASE, x.k4, x.k5, x.k6, x.k7, x.k8 COLLATE NOCASE, x.item_id) - 1 AS seq,
            x.entry_id, x.item_id, x.edition_id,
            {ReplicaRows.Runtime("x.edition_id")} AS runtime_ms
        FROM x CROSS JOIN playlist_entry pe ON pe.id = x.entry_id
        WHERE x.edition_id IS NULL OR EXISTS (SELECT 1 FROM edition_file vf WHERE vf.edition_id = x.edition_id))
        """;

    private static readonly string PlaylistOrder = Order("e.playlist_id = ?2");

    /// <summary>The name a kind has in the replica and the API.</summary>
    internal static string Name(PlaylistKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>The playlists profile_playlist lists for the profile, by name, as listPlaylists answers; with a kind, those of it.</summary>
    internal static List<Playlist> Listing(SqliteConnection db, Guid profile, PlaylistKind? kind = null) =>
        kind is { } k
            ? Read(db, profile, Order("e.playlist_id IN (SELECT k.id FROM playlist k WHERE k.kind = ?2)"), $"p.id IN {Listed} AND p.kind = ?2", Name(k))
            : Read(db, profile, Order("TRUE"), $"p.id IN {Listed}");

    /// <summary>Whether <see cref="Listing"/> of the kind finds a playlist, without reading any.</summary>
    internal static bool Lists(SqliteConnection db, Guid profile, PlaylistKind kind) =>
        db.Long($"SELECT EXISTS (SELECT 1 FROM playlist p WHERE p.id IN {Listed} AND p.kind = ?2)", profile, Name(kind)) == 1;

    /// <summary>
    /// What <see cref="Listing"/> finds, by name, with only what a list of names shows: id, name, kind,
    /// shared and smart.
    /// </summary>
    internal static List<Playlist> Names(SqliteConnection db, Guid profile) =>
        db.Rows($"""
            SELECT p.id, p.name, p.kind, p.owner_id <> ?1 OR EXISTS (SELECT 1 FROM playlist_share s WHERE s.playlist_id = p.id)
                    OR EXISTS (SELECT 1 FROM playlist_household_share s WHERE s.playlist_id = p.id) AS shared,
                EXISTS (SELECT 1 FROM smart_list l WHERE l.playlist_id = p.id) AS smart
            FROM playlist p WHERE p.id IN {Listed} ORDER BY p.name COLLATE NOCASE, p.id
            """, r => ReplicaRows.Known<PlaylistKind>(ReplicaRows.Text(r, "kind")) is { } kind
                ? new Playlist { Id = ReplicaRows.Id(r, "id"), Name = r.GetString(r.GetOrdinal("name")), Kind = kind, Shared = ReplicaRows.Long(r, "shared") == 1, Smart = ReplicaRows.Long(r, "smart") == 1 }
                : null, profile).OfType<Playlist>().ToList();

    /// <summary>One playlist the profile owns or that profile_playlist lists, as getPlaylist answers; null when neither.</summary>
    internal static Playlist? One(SqliteConnection db, Guid profile, Guid id) => Read(db, profile, PlaylistOrder, Reached, id).FirstOrDefault();

    /// <summary>Whether <see cref="One"/> finds the playlist, without reading it.</summary>
    internal static bool Reaches(SqliteConnection db, Guid profile, Guid id) =>
        db.Long($"SELECT EXISTS (SELECT 1 FROM playlist p WHERE {Reached})", profile, id) == 1;

    /// <summary>
    /// Each playlist's rows the profile may see are read in one pass over `order`, which need hold no
    /// playlist but those `condition` keeps.
    /// </summary>
    private static List<Playlist> Read(SqliteConnection db, Guid profile, string order, string condition, params object?[] args) =>
        db.Rows($"""
            SELECT q.*, {ReplicaRows.Art("poster_url", "q.art_item_id")} AS poster_url FROM (
            SELECT p.id, p.owner_id AS owner, p.name, p.kind, p.last_played_at,
                p.created_at, p.modified_at, p.created_by, p.modified_by,
                CASE WHEN p.owner_id = ?1 THEN 'owner'
                    WHEN (SELECT MAX(ra.access = 'write') FROM playlist_reach ra
                        WHERE ra.playlist_id = p.id AND ra.account_id = ?1)
                        AND (SELECT kind FROM account WHERE id = ?1) <> 'kid' THEN 'write'
                    ELSE 'read' END AS access,
                EXISTS (SELECT 1 FROM playlist_share s WHERE s.playlist_id = p.id)
                    OR EXISTS (SELECT 1 FROM playlist_household_share s WHERE s.playlist_id = p.id) AS any_share,
                COALESCE(t.n, 0) AS item_count, COALESCE(t.ms, 0) AS duration_ms,
                COALESCE(t.unwatched, 0) AS unwatched_count, COALESCE(t.started, 0) AS started,
                (SELECT a FROM (SELECT f.rank, f.id,
                    COALESCE(CASE WHEN {Seen("f.item_id")} THEN f.item_id END,
                        (SELECT item.id FROM collection_movie cm JOIN item ON item.id = cm.item_id
                            WHERE cm.collection_id = f.collection_id AND {Seen("item.id")}
                            ORDER BY {ReleaseOrder} {ReplicaRows.SortTitle("item")} COLLATE NOCASE, item.id LIMIT 1)) AS a
                    FROM playlist_entry f WHERE f.playlist_id = p.id) WHERE a IS NOT NULL ORDER BY rank, id LIMIT 1)
                    AS art_item_id,
                (SELECT c.id FROM cover c WHERE c.playlist_id = p.id AND (c.item_id IS NULL
                    OR EXISTS (SELECT 1 FROM playlist_entry ce
                            WHERE ce.playlist_id = p.id AND ce.item_id = c.item_id)
                        AND {Seen("c.item_id")})) AS cover_id,
                (SELECT o.name FROM account_card o WHERE o.id = p.owner_id) AS owner_name,
                EXISTS (SELECT 1 FROM smart_list l WHERE l.playlist_id = p.id) AS smart
            FROM playlist p
                LEFT JOIN (SELECT r.playlist_id, COUNT(*) AS n, COALESCE(SUM(r.runtime_ms), 0) AS ms,
                        SUM(NOT COALESCE(w.watched, 0)) AS unwatched, MAX(COALESCE(w.position_ms, 0) > 0) AS started
                    FROM {order} r
                        LEFT JOIN watch_state w ON w.account_id = ?1 AND w.item_id = r.item_id
                    WHERE {Seen("r.item_id")} GROUP BY r.playlist_id) t ON t.playlist_id = p.id
            WHERE {condition}) q
            ORDER BY q.name COLLATE NOCASE, q.id
            """, r => ReadPlaylist(r, profile), [profile, .. args]).OfType<Playlist>().ToList();

    private static Playlist? ReadPlaylist(SqliteDataReader r, Guid profile)
    {
        if (ReplicaRows.Known<PlaylistKind>(ReplicaRows.Text(r, "kind")) is not { } kind
            || ReplicaRows.Known<PlaylistAccess>(ReplicaRows.Text(r, "access")) is not { } access) return null;
        var owned = access == PlaylistAccess.Owner;
        var id = ReplicaRows.Id(r, "id")!.Value;
        var count = (int)(ReplicaRows.Long(r, "item_count") ?? 0);
        var unwatched = (int)(ReplicaRows.Long(r, "unwatched_count") ?? 0);
        var music = kind == PlaylistKind.Music;
        return new Playlist
        {
            Id = id,
            ProfileId = ReplicaRows.Id(r, "owner"),
            Name = r.GetString(r.GetOrdinal("name")),
            Access = access,
            Shared = !owned || ReplicaRows.Long(r, "any_share") == 1,
            Smart = ReplicaRows.Long(r, "smart") == 1,
            OwnerName = owned ? null : ReplicaRows.Text(r, "owner_name"),
            Kind = kind,
            ItemCount = count,
            UnwatchedCount = music ? null : unwatched,
            WatchStep = music ? null : WatchSteps.Container(count, count - unwatched, ReplicaRows.Long(r, "started") == 1),
            DurationMs = ReplicaRows.Long(r, "duration_ms") ?? 0,
            ArtItemId = ReplicaRows.Id(r, "art_item_id"),
            LastPlayedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "last_played_at")),
            PosterUrl = ReplicaRows.Text(r, "poster_url"),
            ImageUrl = ReplicaRows.Id(r, "cover_id") is { } cover ? $"/api/v2/profiles/{profile}/playlists/{id}/image?v={cover}" : null,
            CreatedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "created_at")),
            ModifiedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "modified_at")),
            CreatedBy = ReplicaRows.Id(r, "created_by"),
            ModifiedBy = ReplicaRows.Id(r, "modified_by"),
        };
    }

    /// <summary>One entry's rows the profile may see: how many and their runtime, how many are watched, whether one has a resume position, and the furthest position with its runtime, which describe a lone row.</summary>
    private sealed record EntryRows(int Count, long Ms, int Watched, bool Started, long PositionMs, long? RuntimeMs);

    private static Dictionary<Guid, EntryRows> Totals(SqliteConnection db, Guid profile, Guid playlist) =>
        db.Rows($"""
            SELECT r.entry_id, COUNT(*) AS n, COALESCE(SUM(r.runtime_ms), 0) AS ms,
                COALESCE(SUM(w.watched), 0) AS watched, COALESCE(MAX(w.position_ms > 0), 0) AS started,
                COALESCE(MAX(w.position_ms), 0) AS position_ms, MAX(w.runtime_ms) AS runtime_ms
            FROM {PlaylistOrder} r
                LEFT JOIN {ReplicaRows.WatchStateTable} w ON w.account_id = ?1 AND w.item_id = r.item_id
            WHERE {Seen("r.item_id")}
            GROUP BY r.entry_id
            """, r => (Entry: ReplicaRows.Id(r, "entry_id")!.Value, Rows: new EntryRows((int)r.GetInt64(1), r.GetInt64(2), (int)r.GetInt64(3),
                r.GetInt64(4) == 1, r.GetInt64(5), ReplicaRows.Long(r, "runtime_ms"))), profile, playlist).ToDictionary(t => t.Entry, t => t.Rows);

    /// <summary>The server's step of an entry of kind, as its entryStep: a movie, episode or video by its lone row, a container by its rows, 100 with no row; none for music.</summary>
    private static int? EntryStep(PlaylistEntryKind kind, EntryRows rows)
    {
        if (kind is PlaylistEntryKind.Song or PlaylistEntryKind.Album or PlaylistEntryKind.Artist) return null;
        var lone = kind is PlaylistEntryKind.Movie or PlaylistEntryKind.Episode or PlaylistEntryKind.Video && rows.Count > 0;
        return lone ? WatchSteps.Title(rows.Watched > 0, rows.PositionMs, rows.RuntimeMs) : WatchSteps.Container(rows.Count, rows.Watched, rows.Started);
    }

    /// <summary>
    /// The playlist's entries in rank order, as listPlaylistEntries answers: positions count every
    /// entry, and a kid, or an adult hiding kids' content, gets only those standing for a row it may see.
    /// </summary>
    internal static List<PlaylistEntry> Entries(SqliteConnection db, Guid profile, Guid playlist)
    {
        var totals = Totals(db, profile, playlist);
        var narrowed = db.Long("SELECT browse_mode FROM profile_audience WHERE account_id = ?1", profile) != 0;
        var rows = db.Rows("""
            SELECT e.id, e.playlist_id, e.item_id, e.collection_id, e.edition_id, e.rank, e.added_at, e.created_at,
                e.modified_at, e.created_by, e.modified_by, i.kind,
                ROW_NUMBER() OVER (ORDER BY e.rank, e.id) - 1 AS position
            FROM playlist_entry e LEFT JOIN item i ON i.id = e.item_id WHERE e.playlist_id = ?1 ORDER BY e.rank, e.id
            """, r => r.GetValue(0) is byte[]? new StoredEntry(r) : null, playlist).OfType<StoredEntry>().Where(s => !narrowed || totals.ContainsKey(s.Id)).ToList();
        var itemIds = rows.Select(s => s.ItemId).OfType<Guid>().ToList();
        var items = CatalogItems(db, profile, itemIds);
        var songs = Songs(db, profile, itemIds);
        var albums = Albums(db, profile, itemIds);
        var artists = Artists(db, profile, itemIds);
        var videos = Videos(db, profile, itemIds);
        var channels = Channels(db, profile, itemIds);
        var collections = Collections(db, profile, rows.Select(s => s.CollectionId).OfType<Guid>());
        var entries = new List<PlaylistEntry>();
        foreach (var row in rows)
        {
            var total = totals.GetValueOrDefault(row.Id) ?? new EntryRows(0, 0, 0, false, 0, null);
            var entry = new PlaylistEntry
            {
                Id = row.Id,
                PlaylistId = row.Playlist,
                Position = row.Position,
                Rank = row.Rank,
                Kind = PlaylistEntryKind.Movie,
                ItemCount = total.Count,
                DurationMs = total.Ms,
                AddedAt = row.AddedAt,
                CreatedAt = row.CreatedAt,
                ModifiedAt = row.ModifiedAt,
                CreatedBy = row.CreatedBy,
                ModifiedBy = row.ModifiedBy,
            };
            if (row.CollectionId is { } collectionId)
            {
                // One the replica lacks is gone, and the server's cascade takes its entries.
                if (!collections.TryGetValue(collectionId, out var collection)) continue;
                collection.MovieCount = total.Count;
                collection.WatchStep = WatchSteps.Container(total.Count, total.Count - collection.UnwatchedCount ?? 0, collection.InProgress == true);
                (entry.Kind, entry.CollectionId, entry.Collection) = (PlaylistEntryKind.Collection, collectionId, collection);
                entry.WatchStep = EntryStep(PlaylistEntryKind.Collection, total);
                entries.Add(entry);
                continue;
            }
            if (row.ItemId is not { } itemId || ReplicaRows.Known<PlaylistEntryKind>(row.ItemKind) is not { } kind) continue;
            (entry.ItemId, entry.Kind, entry.WatchStep) = (itemId, kind, EntryStep(kind, total));
            if (row.EditionId is { } edition)
            {
                entry.EditionId = edition;
                entry.EditionName = CatalogRows.EditionName(db, itemId, edition);
            }
            switch (kind)
            {
                case PlaylistEntryKind.Song: entry.Song = songs.GetValueOrDefault(itemId); break;
                case PlaylistEntryKind.Album: entry.Album = albums.GetValueOrDefault(itemId); break;
                case PlaylistEntryKind.Artist: entry.Artist = artists.GetValueOrDefault(itemId); break;
                case PlaylistEntryKind.Video: entry.Video = videos.GetValueOrDefault(itemId); break;
                case PlaylistEntryKind.Channel: entry.Channel = channels.GetValueOrDefault(itemId); break;
                default:
                    if (items.TryGetValue(itemId, out var found)) (entry.Item, entry.Show) = found;
                    break;
            }
            entries.Add(entry);
        }
        return entries;
    }

    private sealed class StoredEntry(SqliteDataReader r)
    {
        public Guid Id { get; } = ReplicaRows.Id(r, "id")!.Value;
        public Guid Playlist { get; } = ReplicaRows.Id(r, "playlist_id")!.Value;
        public Guid? ItemId { get; } = ReplicaRows.Id(r, "item_id");
        public Guid? CollectionId { get; } = ReplicaRows.Id(r, "collection_id");
        public Guid? EditionId { get; } = ReplicaRows.Id(r, "edition_id");
        public string? Rank { get; } = ReplicaRows.Text(r, "rank");
        public string? ItemKind { get; } = ReplicaRows.Text(r, "kind");
        public int Position { get; } = (int)(ReplicaRows.Long(r, "position") ?? 0);
        public DateTimeOffset? AddedAt { get; } = ReplicaRows.Instant(ReplicaRows.Long(r, "added_at"));
        public DateTimeOffset? CreatedAt { get; } = ReplicaRows.Instant(ReplicaRows.Long(r, "created_at"));
        public DateTimeOffset? ModifiedAt { get; } = ReplicaRows.Instant(ReplicaRows.Long(r, "modified_at"));
        public Guid? CreatedBy { get; } = ReplicaRows.Id(r, "created_by");
        public Guid? ModifiedBy { get; } = ReplicaRows.Id(r, "modified_by");
    }

    /// <summary>What playing the playlist plays to the profile, as listPlaylistPlayOrder answers.</summary>
    internal static List<PlaylistPlayOrderItem> PlayOrder(SqliteConnection db, Guid profile, Guid playlist)
    {
        var rows = db.Rows($"""
            SELECT r.entry_id, r.item_id, i.kind, r.edition_id, r.runtime_ms
            FROM {PlaylistOrder} r JOIN item i ON i.id = r.item_id
            WHERE {Seen("r.item_id")}
            ORDER BY r.seq
            """, r => (Entry: ReplicaRows.Id(r, "entry_id")!.Value, Item: ReplicaRows.Id(r, "item_id")!.Value, Kind: ReplicaRows.Text(r, "kind"),
                Edition: ReplicaRows.Id(r, "edition_id"), Runtime: ReplicaRows.Long(r, "runtime_ms")), profile, playlist);
        var ids = rows.Select(r => r.Item).ToList();
        var songs = Songs(db, profile, ids);
        var videos = Videos(db, profile, ids);
        var items = CatalogItems(db, profile, ids);
        var names = new Dictionary<Guid, string?>();
        var order = new List<PlaylistPlayOrderItem>();
        foreach (var row in rows)
        {
            if (ReplicaRows.Known<PlaylistEntryKind>(row.Kind) is not { } kind) continue;
            var next = new PlaylistPlayOrderItem { EntryId = row.Entry, ItemId = row.Item, Kind = kind, DurationMs = row.Runtime };
            if (row.Edition is { } edition)
            {
                if (!names.TryGetValue(edition, out var name)) names[edition] = name = CatalogRows.EditionName(db, row.Item, edition);
                (next.EditionId, next.EditionName) = (edition, name);
            }
            if (songs.TryGetValue(row.Item, out var song)) (next.Song, next.DurationMs) = (song, song.DurationMs);
            else if (videos.TryGetValue(row.Item, out var video)) next.Video = video;
            else if (items.TryGetValue(row.Item, out var found)) (next.Item, next.Show) = found;
            order.Add(next);
        }
        return order;
    }

    /// <summary>Movies, shows, seasons and episodes by id, each with the show above a season or episode.</summary>
    private static Dictionary<Guid, (Item Item, Item? Show)> CatalogItems(SqliteConnection db, Guid profile, IReadOnlyCollection<Guid> ids)
    {
        if (ids.Count == 0) return [];
        var shows = db.Rows($"""
            SELECT i.id, COALESCE((SELECT p.parent_id FROM item p WHERE p.id = i.parent_id AND p.kind = 'season'), i.parent_id) AS show_id
            FROM item i WHERE i.kind IN ('season', 'episode') AND {ReplicaRows.InIds("i.id", "?1")}
            """, r => (Id: ReplicaRows.Id(r, "id")!.Value, Show: ReplicaRows.Id(r, "show_id")), ReplicaRows.Json(ids))
            .Where(s => s.Show is not null).ToDictionary(s => s.Id, s => s.Show!.Value);
        var all = ReplicaRows.ItemsByIds(db, profile, [.. ids, .. shows.Values]).ToDictionary(i => i.Id!.Value);
        return all.Values.ToDictionary(i => i.Id!.Value, i => (i, shows.TryGetValue(i.Id!.Value, out var s) ? all.GetValueOrDefault(s) : null));
    }

    private static Dictionary<Guid, MusicSong> Songs(SqliteConnection db, Guid profile, IReadOnlyCollection<Guid> ids) =>
        ids.Count == 0 ? [] : db.Rows($"""
            SELECT {ReplicaRows.Art("poster_url", "s.id")} AS poster_url, s.id, s.library_id, s.parent_id, s.parsed_title,
                s.disc_number, s.track_number, m.album_title, m.album_artist_id, m.performer_id, m.artist_name,
                m.duration_ms, m.year, m.codec, m.unavailable
            FROM music_song m JOIN item s ON s.id = m.item_id WHERE {ReplicaRows.InIds("m.item_id", "?2")}
            """, r =>
        {
            var codec = ReplicaRows.Text(r, "codec");
            return new MusicSong
            {
                Id = ReplicaRows.Id(r, "id"),
                LibraryId = ReplicaRows.Id(r, "library_id"),
                AlbumId = ReplicaRows.Id(r, "parent_id"),
                AlbumTitle = ReplicaRows.Text(r, "album_title"),
                AlbumArtistId = ReplicaRows.Id(r, "album_artist_id"),
                ArtistId = ReplicaRows.Id(r, "performer_id"),
                ArtistName = ReplicaRows.Text(r, "artist_name"),
                Title = r.GetString(r.GetOrdinal("parsed_title")),
                DiscNumber = (int?)ReplicaRows.Long(r, "disc_number"),
                TrackNumber = (int?)ReplicaRows.Long(r, "track_number"),
                DurationMs = ReplicaRows.Long(r, "duration_ms"),
                Year = (int?)ReplicaRows.Long(r, "year"),
                Codec = codec,
                Lossless = codec is not null && (codec is "flac" or "alac" or "wavpack" || codec.StartsWith("pcm_", StringComparison.Ordinal)),
                Unavailable = ReplicaRows.Long(r, "unavailable") == 1 ? true : null,
                PosterUrl = ReplicaRows.Text(r, "poster_url"),
            };
        }, profile, ReplicaRows.Json(ids)).ToDictionary(s => s.Id!.Value);

    private static Dictionary<Guid, MusicAlbum> Albums(SqliteConnection db, Guid profile, IReadOnlyCollection<Guid> ids) =>
        ids.Count == 0 ? [] : db.Rows($"""
            SELECT al.id, al.library_id, al.parent_id, al.parsed_title, al.parsed_year, al.added_at, ma.artist_name,
                ma.song_count, ma.duration_ms, ma.lossless, {ReplicaRows.Art("poster_url", "al.id")} AS poster_url
            FROM music_album ma JOIN item al ON al.id = ma.item_id WHERE {ReplicaRows.InIds("ma.item_id", "?2")}
            """, r => new MusicAlbum
        {
            Id = ReplicaRows.Id(r, "id"),
            LibraryId = ReplicaRows.Id(r, "library_id"),
            ArtistId = ReplicaRows.Id(r, "parent_id"),
            ArtistName = ReplicaRows.Text(r, "artist_name"),
            Title = r.GetString(r.GetOrdinal("parsed_title")),
            Year = (int?)ReplicaRows.Long(r, "parsed_year"),
            SongCount = (int?)ReplicaRows.Long(r, "song_count"),
            DurationMs = ReplicaRows.Long(r, "duration_ms"),
            Lossless = ReplicaRows.Long(r, "lossless") == 1,
            AddedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "added_at")),
            PosterUrl = ReplicaRows.Text(r, "poster_url"),
            Genres = [],
        }, profile, ReplicaRows.Json(ids)).ToDictionary(a => a.Id!.Value);

    private static Dictionary<Guid, MusicArtist> Artists(SqliteConnection db, Guid profile, IReadOnlyCollection<Guid> ids) =>
        ids.Count == 0 ? [] : db.Rows($"""
            SELECT a.id, a.library_id, a.parsed_title, a.sort_title, a.added_at, mr.album_count, mr.song_count,
                {ReplicaRows.Art("poster_url", "a.id")} AS poster_url
            FROM music_artist mr JOIN item a ON a.id = mr.item_id WHERE {ReplicaRows.InIds("mr.item_id", "?2")}
            """, r => new MusicArtist
        {
            Id = ReplicaRows.Id(r, "id"),
            LibraryId = ReplicaRows.Id(r, "library_id"),
            Name = r.GetString(r.GetOrdinal("parsed_title")),
            SortName = ReplicaRows.Text(r, "sort_title") ?? r.GetString(r.GetOrdinal("parsed_title")),
            AlbumCount = (int?)ReplicaRows.Long(r, "album_count"),
            SongCount = (int?)ReplicaRows.Long(r, "song_count"),
            AddedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "added_at")),
            PosterUrl = ReplicaRows.Text(r, "poster_url"),
            Genres = [],
        }, profile, ReplicaRows.Json(ids)).ToDictionary(a => a.Id!.Value);

    /// <summary>YouTube videos by id with the profile's watch state; one the profile may not open is left out.</summary>
    private static Dictionary<Guid, YouTubeVideo> Videos(SqliteConnection db, Guid profile, IReadOnlyCollection<Guid> ids) =>
        ids.Count == 0 ? [] : db.Rows($"""
            SELECT v.id, v.library_id, v.parent_id, c.parsed_title AS channel_title, v.parsed_title, v.added_at,
                {ReplicaRows.Art("poster_url", "v.id")} AS poster_url, {ReplicaRows.Art("poster_url", "c.id")} AS channel_poster_url,
                (SELECT f.duration_ms FROM {ReplicaRows.ItemFile} x JOIN media_file f ON f.id = x.media_file_id
                    WHERE x.item_id = v.id ORDER BY f.id LIMIT 1) AS dur,
                COALESCE(w.watched, 0) AS watched, COALESCE(w.position_ms, 0) AS position_ms, w.last_played_at,
                {ReplicaRows.Unavailable("v.id")} AS unavailable
            FROM item v JOIN item c ON c.id = v.parent_id
                LEFT JOIN watch_state w ON w.item_id = v.id AND w.account_id = ?1
            WHERE v.kind = 'video' AND {ReplicaRows.InIds("v.id", "?2")} AND {ReplicaRows.Seen("v.id")}
            """, r =>
        {
            var (watched, position, duration) = (r.GetInt64(r.GetOrdinal("watched")) == 1, r.GetInt64(r.GetOrdinal("position_ms")), ReplicaRows.Long(r, "dur"));
            return new YouTubeVideo
            {
                Id = ReplicaRows.Id(r, "id"),
                LibraryId = ReplicaRows.Id(r, "library_id"),
                ChannelId = ReplicaRows.Id(r, "parent_id"),
                ChannelTitle = ReplicaRows.Text(r, "channel_title"),
                Title = r.GetString(r.GetOrdinal("parsed_title")),
                DurationMs = duration,
                Watched = watched,
                PositionMs = position,
                WatchStep = WatchSteps.Title(watched, position, duration),
                LastPlayedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "last_played_at")),
                AddedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "added_at")),
                Unavailable = ReplicaRows.Long(r, "unavailable") == 1 ? true : null,
                PosterUrl = ReplicaRows.Text(r, "poster_url"),
                ChannelPosterUrl = ReplicaRows.Text(r, "channel_poster_url"),
            };
        }, profile, ReplicaRows.Json(ids)).ToDictionary(v => v.Id!.Value);

    private static Dictionary<Guid, YouTubeChannel> Channels(SqliteConnection db, Guid profile, IReadOnlyCollection<Guid> ids) =>
        ids.Count == 0 ? [] : db.Rows($"""
            SELECT c.id, c.library_id, c.parsed_title, c.added_at, {ReplicaRows.Art("poster_url", "c.id")} AS poster_url,
                (SELECT COUNT(*) FROM item v WHERE v.parent_id = c.id) AS video_count
            FROM item c WHERE c.kind = 'channel' AND {ReplicaRows.InIds("c.id", "?2")} AND {ReplicaRows.Seen("c.id")}
            """, r => new YouTubeChannel
        {
            Id = ReplicaRows.Id(r, "id"),
            LibraryId = ReplicaRows.Id(r, "library_id"),
            Title = r.GetString(r.GetOrdinal("parsed_title")),
            VideoCount = (int?)ReplicaRows.Long(r, "video_count"),
            AddedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "added_at")),
            PosterUrl = ReplicaRows.Text(r, "poster_url"),
        }, profile, ReplicaRows.Json(ids)).ToDictionary(c => c.Id!.Value);

    /// <summary>The collections by id, whoever may see them, with the art and progress the profile is shown, for a playlist entry to fill in.</summary>
    private static Dictionary<Guid, Collection> Collections(SqliteConnection db, Guid profile, IEnumerable<Guid> ids)
    {
        var list = ids.Distinct().ToList();
        return list.Count == 0 ? [] : db.Rows($"""
            SELECT c.id, c.name, c.overview, c.tmdb_id, c.created_at, c.modified_at,
                (SELECT COUNT(*) FROM collection_movie cm WHERE cm.collection_id = c.id AND {Seen("cm.item_id")}
                    AND NOT EXISTS (SELECT 1 FROM watch_state w WHERE w.account_id = ?1 AND w.item_id = cm.item_id AND w.watched)) AS unwatched_count,
                EXISTS (SELECT 1 FROM collection_movie cm JOIN watch_state w ON w.item_id = cm.item_id AND w.account_id = ?1
                    WHERE cm.collection_id = c.id AND {Seen("cm.item_id")} AND w.position_ms > 0) AS in_progress,
                (SELECT poster_url FROM profile_collection_art WHERE account_id = ?1 AND collection_id = c.id) AS poster_url,
                (SELECT backdrop_url FROM profile_collection_art WHERE account_id = ?1 AND collection_id = c.id) AS backdrop_url
            FROM collection c WHERE {ReplicaRows.InIds("c.id", "?2")}
            """, r => new Collection
        {
            Id = ReplicaRows.Id(r, "id"),
            Name = r.GetString(r.GetOrdinal("name")),
            Overview = ReplicaRows.Text(r, "overview"),
            TmdbId = ReplicaRows.Long(r, "tmdb_id"),
            UnwatchedCount = (int?)ReplicaRows.Long(r, "unwatched_count"),
            InProgress = ReplicaRows.Long(r, "in_progress") == 1,
            PosterUrl = ReplicaRows.Text(r, "poster_url"),
            BackdropUrl = ReplicaRows.Text(r, "backdrop_url"),
            CreatedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "created_at")),
            ModifiedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "modified_at")),
        }, profile, ReplicaRows.Json(list)).ToDictionary(c => c.Id!.Value);
    }

    /// <summary>
    /// The profile's place in the playlist from the replica's anchor, whose play order is items:
    /// the anchor's seq while that row still holds its item, else the item's first row, else the
    /// rows from its seq on; resuming while that item has a position. Null with no anchor.
    /// </summary>
    internal static PlaylistProgress? Anchor(SqliteConnection db, Guid profile, Guid playlist, IReadOnlyList<PlaylistPlayOrderItem> items)
    {
        var anchor = db.Rows("SELECT seq, item_id FROM playlist_progress WHERE account_id = ?1 AND playlist_id = ?2",
            r => (Seq: (int)r.GetInt64(0), Item: ReplicaRows.Id(r, "item_id")), profile, playlist);
        if (anchor.Count == 0) return null;
        var (seq, item) = anchor[0];
        var index = item is { } it && seq < items.Count && items[seq].ItemId == it ? seq
            : item is { } first && items.ToList().FindIndex(i => i.ItemId == first) is >= 0 and var found ? found
            : Math.Min(seq, items.Count);
        if (index >= items.Count) return new PlaylistProgress { PlaylistId = playlist, Status = ContainerProgressStatus.Complete, Index = items.Count, Count = items.Count };
        var current = items[index];
        var position = db.Long("SELECT position_ms FROM watch_state WHERE account_id = ?1 AND item_id = ?2", profile, current.ItemId) ?? 0;
        return new PlaylistProgress
        {
            PlaylistId = playlist,
            Status = position > 0 ? ContainerProgressStatus.Resuming : ContainerProgressStatus.Next,
            Index = index,
            Count = items.Count,
            EntryId = current.EntryId,
            ItemId = current.ItemId,
        };
    }

    /// <summary>The ranks of the playlist's entries other than `except`, in order, as (id, rank).</summary>
    private static List<(Guid Id, string Rank)> Stored(SqliteConnection db, Guid playlist, Guid? except) =>
        db.Rows("SELECT id, rank FROM playlist_entry WHERE playlist_id = ?1 AND id IS NOT ?2 ORDER BY rank, id",
            r => (ReplicaRows.Id(r, "id")!.Value, r.GetString(1)), playlist, except);

    /// <summary>
    /// Ranks for n entries appended after the playlist's last, as the server ranks a batch.
    /// </summary>
    internal static List<string> RanksLast(SqliteConnection db, Guid playlist, int count) =>
        FractionalIndex.Keys(Stored(db, playlist, null).LastOrDefault().Rank, null, count);

    /// <summary>A rank for position `at` among the playlist's entries other than `except`: past the end is last, and no key sorts between two equal ranks, so a place between them lands after both.</summary>
    internal static string RankAt(SqliteConnection db, Guid playlist, Guid? except, int at) => Key(Stored(db, playlist, except).Select(e => e.Rank).ToList(), at);

    /// <summary>
    /// A rank for the place straight after the entry `after`, or at the top when null, among the
    /// playlist's entries other than `except`: where a move lands when entries between `after` and
    /// the next shown one are hidden, which keep their order. An `after` no longer there is last.
    /// </summary>
    internal static string RankAfter(SqliteConnection db, Guid playlist, Guid? except, Guid? after)
    {
        var entries = Stored(db, playlist, except);
        var position = after is { } a ? entries.FindIndex(e => e.Id == a) is >= 0 and var i ? i + 1 : entries.Count : 0;
        return Key([.. entries.Select(e => e.Rank)], position);
    }

    private static string Key(List<string> ranks, int position)
    {
        var at = Math.Clamp(position, 0, ranks.Count);
        var lower = at > 0 ? ranks[at - 1] : null;
        return FractionalIndex.Key(lower, ranks.Skip(at).FirstOrDefault(r => r != lower));
    }
}
