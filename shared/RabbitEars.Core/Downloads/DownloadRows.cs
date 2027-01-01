using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Downloads;

/// <summary>
/// The titles a download target stands for to a profile, read from the replica as the server
/// expands one playlist entry, of what the profile may open.
/// </summary>
internal static class DownloadRows
{
    /// <param name="EditionId">Named only for a movie or episode asked for with one; null plays the default.</param>
    internal sealed record Title(Guid ItemId, Guid? EditionId, Guid LibraryId, DownloadTitle_kind Kind);

    /// <summary>In play order, once each; null when the profile may not see the target.</summary>
    internal static List<Title>? Titles(SqliteConnection db, KeepTarget target, Guid profile)
    {
        List<(Guid Item, Guid? Edition)> ids;
        switch (target.Scope)
        {
            case KeepScope.Item:
                if (db.Long($"SELECT {ReplicaRows.Seen("?2")}", profile, target.Id) != 1) return null;
                ids = db.Rows(Item, r => (Sql.Id((byte[])r[0]), (Guid?)null), profile, target.Id);
                break;
            case KeepScope.Collection:
                ids = db.Rows(Collection, r => (Sql.Id((byte[])r[0]), (Guid?)null), profile, target.Id);
                if (ids.Count == 0) return null;
                break;
            default:
                if (db.Long("""
                    SELECT 1 FROM playlist p WHERE p.id = ?2
                        AND (p.owner_id = ?1 OR p.id IN (SELECT playlist_id FROM profile_playlist WHERE account_id = ?1))
                    """, profile, target.Id) is null) return null;
                ids = db.Rows($"""
                    SELECT r.item_id, r.edition_id FROM playlist_row r
                    WHERE r.playlist_id = ?2 AND {ReplicaRows.Seen("r.item_id")} ORDER BY r.seq
                    """, r => (Sql.Id((byte[])r[0]), r.IsDBNull(1) ? (Guid?)null : Sql.Id((byte[])r[1])), profile, target.Id);
                break;
        }
        var items = db.Rows($"SELECT id, library_id, kind FROM item WHERE {ReplicaRows.InIds("id", "?1")}",
                r => (Id: Sql.Id((byte[])r[0]), Library: Sql.Id((byte[])r[1]), Kind: r.GetString(2)), ReplicaRows.Json(ids.Select(i => i.Item)))
            .ToDictionary(r => r.Id);
        var seen = new HashSet<Guid>();
        var titles = new List<Title>();
        foreach (var (id, edition) in ids)
        {
            if (!seen.Add(id) || !items.TryGetValue(id, out var row) || Kind(row.Kind) is not { } kind) continue;
            var single = target.Scope == KeepScope.Item && id == target.Id;
            titles.Add(new(id, single ? target.EditionId : edition, row.Library, kind));
        }
        return titles;
    }

    /// <summary>What holds a title: its parents up to the top, and a song's performer.</summary>
    internal static List<Guid> Above(SqliteConnection db, Guid item) =>
        db.Rows("""
            WITH RECURSIVE up(id) AS (SELECT parent_id FROM item WHERE id = ?1
                UNION SELECT i.parent_id FROM item i JOIN up ON i.id = up.id)
            SELECT id FROM up WHERE id IS NOT NULL
            UNION SELECT artist_id FROM item WHERE id = ?1 AND kind = 'song' AND artist_id IS NOT NULL
            """, r => Sql.Id((byte[])r[0]), item);

    /// <summary>The poster and backdrop addresses of the items, as the profile is shown them.</summary>
    internal static List<string> Art(SqliteConnection db, Guid profile, IReadOnlyList<Guid> items) =>
        db.Rows($"SELECT poster_url, backdrop_url FROM profile_art WHERE account_id = ?1 AND item_id IN ({Sql.Marks(items.Count, 2)})",
            r => new[] { ReplicaRows.Text(r, "poster_url"), ReplicaRows.Text(r, "backdrop_url") }, [profile, .. items.Cast<object?>()])
            .SelectMany(urls => urls).OfType<string>().Distinct().ToList();

    /// <summary>What a kept collection or playlist shows: a collection's poster and backdrop, a playlist's cover and its art title's poster.</summary>
    internal static List<string> Art(SqliteConnection db, Guid profile, KeepTarget target) => target.Scope switch
    {
        KeepScope.Collection => db.Rows("SELECT poster_url, backdrop_url FROM profile_collection_art WHERE account_id = ?1 AND collection_id = ?2",
            r => new[] { ReplicaRows.Text(r, "poster_url"), ReplicaRows.Text(r, "backdrop_url") }, profile, target.Id)
            .SelectMany(urls => urls).OfType<string>().ToList(),
        KeepScope.Playlist => PlaylistRows.One(db, profile, target.Id) is { } playlist ? new[] { playlist.ImageUrl, playlist.PosterUrl }.OfType<string>().ToList() : [],
        _ => [],
    };

    private static DownloadTitle_kind? Kind(string kind) => kind switch
    {
        "movie" => DownloadTitle_kind.Movie,
        "episode" => DownloadTitle_kind.Episode,
        "song" => DownloadTitle_kind.Song,
        "video" => DownloadTitle_kind.Video,
        _ => null,
    };

    /// <summary>
    /// A movie, episode, song or video stands for itself; a channel for its videos by publish date,
    /// oldest first; a show or season for its episodes, a show's by season with specials last; an
    /// album for its songs by disc and track; an artist for its albums' songs, newest album first,
    /// and the songs it performs on other albums.
    /// </summary>
    private static readonly string Item = $"""
        WITH x(item_id, k1, k2, k3, k4, k5, k6, k7, k8) AS (
            SELECT i.id, 0, 0, '', 0, 0, 0, 0, '' FROM item i
            WHERE i.id = ?2 AND i.kind IN ('movie', 'episode', 'song', 'video')
            UNION ALL
            SELECT v.id, p.at IS NULL, COALESCE(p.at, 0), '', v.added_at, 0, 0, 0, '' FROM item v
            LEFT JOIN (SELECT item_id, MAX(published_at) AS at FROM item_metadata GROUP BY item_id) p ON p.item_id = v.id
            WHERE v.parent_id = ?2 AND v.kind = 'video'
            UNION ALL
            SELECT ep.id, COALESCE(se.season_number, 0) = 0, se.season_number, '', se.id, 0, 0, ep.episode_number, ''
            FROM item se JOIN item ep ON ep.parent_id = se.id AND ep.kind = 'episode'
            WHERE se.parent_id = ?2 AND se.kind = 'season'
            UNION ALL
            SELECT ep.id, 0, 0, '', 0, 0, 0, ep.episode_number, '' FROM item ep
            WHERE ep.parent_id = ?2 AND ep.kind = 'episode'
            UNION ALL
            SELECT s.id, 0, 0, '', 0, COALESCE(s.disc_number, 1), s.track_number IS NULL, s.track_number,
                COALESCE(s.sort_title, s.parsed_title)
            FROM item s WHERE s.parent_id = ?2 AND s.kind = 'song'
            UNION ALL
            SELECT s.id, al.parsed_year IS NULL, -al.parsed_year, COALESCE(al.sort_title, al.parsed_title), al.id,
                COALESCE(s.disc_number, 1), s.track_number IS NULL, s.track_number, COALESCE(s.sort_title, s.parsed_title)
            FROM item al JOIN item s ON s.parent_id = al.id AND s.kind = 'song'
            WHERE al.parent_id = ?2 AND al.kind = 'album'
            UNION ALL
            SELECT s.id, al.parsed_year IS NULL, -al.parsed_year, COALESCE(al.sort_title, al.parsed_title), al.id,
                COALESCE(s.disc_number, 1), s.track_number IS NULL, s.track_number, COALESCE(s.sort_title, s.parsed_title)
            FROM item s JOIN item al ON al.id = s.parent_id AND al.parent_id != ?2
            WHERE s.artist_id = ?2 AND s.kind = 'song'
        )
        SELECT item_id FROM x WHERE {ReplicaRows.Seen("x.item_id")}
        ORDER BY k1, k2, k3 COLLATE NOCASE, k4, k5, k6, k7, k8 COLLATE NOCASE, item_id
        """;

    /// <summary>A collection's movies by release date, undated last, then title.</summary>
    private static readonly string Collection = $"""
        SELECT item.id FROM collection_movie cm JOIN item ON item.id = cm.item_id
        WHERE cm.collection_id = ?2 AND {ReplicaRows.Seen("item.id")}
        ORDER BY COALESCE((SELECT md.release_date FROM shown_metadata md WHERE md.item_id = item.id),
            CAST(item.parsed_year AS TEXT), '~'), item.sort_title COLLATE NOCASE, item.id
        """;
}
