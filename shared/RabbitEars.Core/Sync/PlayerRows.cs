using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Sync;

/// <summary>How the player and the Up next card name a title, and its length.</summary>
internal sealed record PlayerTitle(string Title, string? Subtitle, string Card, long? RuntimeMs, string? Poster, bool Episode, bool Video = false);

/// <summary>The active profile's settings the video player goes by; a setting never chosen is null.</summary>
internal sealed record PlayerSettings(bool Autoplay, string? AudioLanguage, SkipMode? IntroSkip, SkipMode? CreditsSkip);

/// <summary>What follows a title in the player: the request that plays it, and its place in a playlist or collection.</summary>
internal sealed record PlayerNext(PlayRequest Request, string? Line);

/// <summary>The video player's reads over the replica for a profile bound at ?1.</summary>
internal static class PlayerRows
{
    /// <summary>collection.Order over item: by release date, a bare year before full dates of that year, undated last, then sort title.</summary>
    private static readonly string CollectionOrder = $"""
        {Released} IS NULL, {Released}, {ReplicaRows.SortTitle("item")} COLLATE NOCASE, item.id
        """;

    private const string Released =
        "COALESCE((SELECT md.release_date FROM shown_metadata md WHERE md.item_id = item.id), CAST(item.parsed_year AS TEXT))";

    /// <summary>An episode's show's episodes, as item.episodes, for the episode at ?2.</summary>
    private const string ShowEpisodes = """
        FROM item JOIN item se ON se.id = item.parent_id WHERE +item.kind = 'episode'
            AND se.parent_id = (SELECT ps.parent_id FROM item pe JOIN item ps ON ps.id = pe.parent_id WHERE pe.id = ?2)
        """;

    /// <summary>A movie's TMDB collection while the server shows its metadata, as collection.franchise, for the movie at ?2.</summary>
    private static readonly string Franchise = $"""
        FROM collection_movie cm JOIN item ON item.id = cm.item_id
        WHERE cm.collection_id = (SELECT x.collection_id FROM collection_movie x WHERE x.item_id = ?2 AND {ReplicaShown.UsesRemote})
        """;

    /// <summary>A video's channel's videos, oldest first, as youtube.NextVideo, for the video at ?2.</summary>
    private const string ChannelVideos = """
        FROM item LEFT JOIN item_metadata m ON m.item_id = item.id AND m.source = 'local'
        WHERE +item.kind = 'video' AND item.parent_id = (SELECT pv.parent_id FROM item pv WHERE pv.id = ?2)
        """;

    private const string VideoOrder = "m.published_at IS NULL, m.published_at, item.added_at, item.id";

    /// <summary>
    /// An episode as its show, with "S1 E2 · Title" under it and "Show · S1 E2 · Title" on the card;
    /// a movie with its edition's name when it has several and edition names one; a video by its own
    /// title alone. Null for an item the profile may not open, or none.
    /// </summary>
    internal static PlayerTitle? Title(SqliteConnection db, Guid profile, Guid id, Guid? edition)
    {
        if (CatalogRows.Item(db, profile, id) is not { } item) return Video(db, profile, id);
        var cut = item.Editions?.FirstOrDefault(e => edition is { } picked ? e.Id == picked : e.IsDefault == true);
        var runtime = cut?.RuntimeMs ?? item.Metadata?.RuntimeMinutes * 60_000L;
        if (item.Kind == ItemKind.Episode)
        {
            // An episode's row carries no season number; its season's does.
            if (item.SeasonNumber is null && item.ParentId is { } season)
                item.SeasonNumber = ReplicaRows.ItemsByIds(db, profile, [season]).FirstOrDefault()?.SeasonNumber;
            var line = Words.Join(Titles.EpisodeCode(item), Titles.EpisodeTitle(item));
            return new(item.ShowTitle ?? Titles.Title(item), line, Words.Join(item.ShowTitle, line), runtime, item.PosterUrl, true);
        }
        var name = item.Editions is { Count: > 1 } && edition is not null ? Words.Join(Titles.Title(item), cut?.Name) : Titles.Title(item);
        return new(name, null, name, runtime, item.PosterUrl, false);
    }

    private static PlayerTitle? Video(SqliteConnection db, Guid profile, Guid id) =>
        db.Rows($"""
            SELECT v.parsed_title, {ReplicaRows.Art("poster_url", "v.id")} AS poster_url,
                (SELECT f.duration_ms FROM {ReplicaRows.ItemFile} x JOIN media_file f ON f.id = x.media_file_id
                    WHERE x.item_id = v.id ORDER BY f.id LIMIT 1) AS duration_ms
            FROM item v JOIN item c ON c.id = v.parent_id WHERE v.id = ?2 AND v.kind = 'video'
            """, r => new PlayerTitle(r.GetString(0), null, r.GetString(0), ReplicaRows.Long(r, "duration_ms"),
            ReplicaRows.Text(r, "poster_url"), false, true), profile, id).FirstOrDefault();

    internal static PlayerSettings Settings(SqliteConnection db, Guid profile) =>
        db.Rows("SELECT no_autoplay, audio_language, intro_skip, credits_skip FROM account WHERE id = ?1", r => new PlayerSettings(
            ReplicaRows.Long(r, "no_autoplay") != 1, ReplicaRows.Text(r, "audio_language"),
            ReplicaRows.Known<SkipMode>(ReplicaRows.Text(r, "intro_skip")), ReplicaRows.Known<SkipMode>(ReplicaRows.Text(r, "credits_skip"))), profile)
        .FirstOrDefault() ?? new PlayerSettings(true, null, null, null);

    /// <summary>The file's intro and credits segments by start, as getMediaFile answers them.</summary>
    internal static List<MediaSegment> Segments(SqliteConnection db, Guid file) =>
        db.Rows("SELECT id, kind, start_ms, end_ms FROM media_segment WHERE media_file_id = ?1 ORDER BY start_ms", r => new MediaSegment
        {
            Id = ReplicaRows.Id(r, "id"),
            Kind = ReplicaRows.Known<MediaSegment_kind>(ReplicaRows.Text(r, "kind")),
            StartMs = ReplicaRows.Long(r, "start_ms"),
            EndMs = ReplicaRows.Long(r, "end_ms"),
        }, file);

    /// <summary>
    /// What follows cur for the profile, as getUpNext answers: a shuffle's next item, the next row of
    /// a playlist or collection, else the episode, movie of its franchise or video after it. Only
    /// what the profile may open with a file on disk counts; null for nothing, or a title it may not open.
    /// </summary>
    internal static PlayerNext? Next(SqliteConnection db, Guid profile, PlayRequest cur)
    {
        if (db.Long($"SELECT 1 FROM item i WHERE i.id = ?2 AND {ReplicaRows.Seen("i.id")}", profile, cur.ItemId) is null) return null;
        if (cur.Queue is { } queue)
        {
            for (var i = 0; i < queue.Count; i++)
                if (db.Long($"SELECT NOT {ReplicaRows.Unavailable("i.id")} FROM item i WHERE i.id = ?2 AND {ReplicaRows.Seen("i.id")}", profile, queue[i]) == 1)
                    return new(new PlayRequest(queue[i]) { PositionMs = 0, Queue = [.. queue.Skip(i + 1)] }, null);
            return null;
        }
        if (cur.PlaylistId is { } playlist)
        {
            if (db.Long("""
                SELECT 1 FROM playlist p WHERE p.id = ?2
                    AND (p.owner_id = ?1 OR p.id IN (SELECT playlist_id FROM profile_playlist WHERE account_id = ?1))
                """, profile, playlist) is null) return null;
            var rows = Rows(db, profile, $"""
                SELECT r.item_id, r.edition_id, {ReplicaRows.Unavailable("r.item_id")} AS gone FROM playlist_row r
                WHERE r.playlist_id = ?2 AND {ReplicaRows.Browsed("r.item_id")} ORDER BY r.seq
                """, playlist);
            if (After(rows, cur.ItemId, cur.Index) is not { } at) return null;
            var name = db.Text("SELECT name FROM playlist WHERE id = ?1", playlist);
            return new(new PlayRequest(rows[at].Item) { PositionMs = 0, EditionId = rows[at].Edition, PlaylistId = playlist, Index = at },
                $"{at + 1} of {rows.Count} in {name}");
        }
        if (cur.CollectionId is { } collection)
        {
            var rows = Rows(db, profile, $"""
                SELECT item.id, NULL, {ReplicaRows.Unavailable("item.id")} AS gone FROM collection_movie cm JOIN item ON item.id = cm.item_id
                WHERE cm.collection_id = ?2 AND {ReplicaRows.Browsed("item.id")} ORDER BY {CollectionOrder}
                """, collection);
            if (After(rows, cur.ItemId, null) is not { } at) return null;
            var name = db.Text("SELECT name FROM collection WHERE id = ?1", collection);
            return new(new PlayRequest(rows[at].Item) { PositionMs = 0, CollectionId = collection }, $"{at + 1} of {rows.Count} in {name}");
        }
        var (from, order) = db.Text("SELECT kind FROM item WHERE id = ?1", cur.ItemId) switch
        {
            "episode" => (ShowEpisodes, CatalogRows.EpisodeOrder),
            "movie" => (Franchise, CollectionOrder),
            "video" => (ChannelVideos, VideoOrder),
            _ => (null, null),
        };
        if (from is null) return null;
        var next = db.Rows($"""
            WITH o AS (SELECT item.id, ROW_NUMBER() OVER (ORDER BY {order}) AS pos {from}
                AND (item.id = ?2 OR {ReplicaRows.Seen("item.id")} AND NOT {ReplicaRows.Unavailable("item.id")}))
            SELECT id FROM o WHERE pos > (SELECT pos FROM o WHERE id = ?2) ORDER BY pos LIMIT 1
            """, r => ReplicaRows.Id(r, "id"), profile, cur.ItemId).FirstOrDefault();
        // What follows an episode of a show's own Play is a play of the same sitting.
        return next is { } id ? new(new PlayRequest(id) { PositionMs = 0, ShowId = from == ShowEpisodes ? cur.ShowId : null }, null) : null;
    }

    private sealed record Row(Guid Item, Guid? Edition, bool Gone);

    private static List<Row> Rows(SqliteConnection db, Guid profile, string sql, Guid of) =>
        db.Rows(sql, r => new Row(Sql.Id((byte[])r.GetValue(0)), r.IsDBNull(1) ? null : Sql.Id((byte[])r.GetValue(1)), r.GetInt64(2) == 1), profile, of);

    /// <summary>NextRow: the index of the row after index when it holds item, else after item's first row, that is not gone.</summary>
    private static int? After(List<Row> rows, Guid item, int? index)
    {
        var at = index is { } i && i >= 0 && i < rows.Count && rows[i].Item == item ? i : rows.FindIndex(r => r.Item == item);
        if (at < 0) return null;
        for (var n = at + 1; n < rows.Count; n++)
            if (!rows[n].Gone) return n;
        return null;
    }
}
