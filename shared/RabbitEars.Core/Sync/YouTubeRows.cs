using Microsoft.Data.Sqlite;
using Microsoft.Kiota.Abstractions;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Sync;

/// <summary>youtube.VideoFilter: null is no constraint, and a null sort is newest.</summary>
internal sealed record VideoFilter
{
    public Guid? ChannelId { get; init; }

    public Guid? Id { get; init; }

    public bool Unwatched { get; init; }

    /// <summary>Only the profile's favorites; the server's listing takes no such filter.</summary>
    public bool Favorites { get; init; }

    public YouTubeVideoSort? Sort { get; init; }

    public bool Reversed { get; init; }

    public int Limit { get; init; } = 100;

    public int Offset { get; init; }

    /// <summary>A listing goes by what the profile browses; a video asked for by id, by what it may open.</summary>
    public bool Open { get; init; }

    /// <summary>Only these; null is no constraint.</summary>
    public IReadOnlyCollection<Guid>? Only { get; init; }

    /// <summary>A title holding this, as search matches; with no sort, a title starting with it first.</summary>
    public string? Query { get; init; }

    /// <summary>The arguments every statement here binds: ?1 the profile, then ?2 to ?9 as these.</summary>
    internal object?[] Args(Guid profile) =>
        [profile, ChannelId, Id, Unwatched, Favorites, Only is null ? null : ReplicaRows.Json(Only), Query, Limit + 1, Offset];
}

/// <summary>
/// Channels and videos as the server's youtube.Repo reads them, over the replica for the profile
/// bound at ?1.
/// </summary>
internal static class YouTubeRows
{
    /// <summary>A channel's videos are ordered oldest first by these, a video with no publish day last.</summary>
    private const string Oldest = "m.published_at IS NULL, m.published_at, v.added_at, v.id";

    private const string Newest = "m.published_at IS NULL, m.published_at DESC, v.added_at DESC, v.id DESC";

    /// <summary>
    /// Channels with videos, by title or latest (newest video first), either reversed; with a query
    /// and no sort, a title starting with the query first. With an id, that one, with videos or
    /// none; read through what the profile may open. At most limit.
    /// </summary>
    internal static List<YouTubeChannel> Channels(
        SqliteConnection db, Guid profile, YouTubeChannelSort? sort = null, bool reversed = false, Guid? id = null, string? query = null, int limit = -1)
    {
        const string title = "c.parsed_title COLLATE NOCASE, c.id";
        var by = sort == YouTubeChannelSort.Latest ? $"last IS NULL, last DESC, {title}"
            : sort is null && query is not null ? $"instr(lower(c.parsed_title), lower(?3)) != 1, {title}"
            : title;
        return db.Rows($"""
            SELECT c.id, c.library_id, c.parsed_title, c.added_at, c.audience, c.shown_audience,
                {ReplicaRows.Art("poster_url", "c.id")} AS poster_url,
                (SELECT m.overview FROM shown_metadata m WHERE m.item_id = c.id) AS overview,
                (SELECT COUNT(*) FROM item v WHERE v.parent_id = c.id) AS video_count,
                (SELECT COUNT(*) FROM item v WHERE v.parent_id = c.id AND NOT EXISTS (SELECT 1 FROM watch_state w
                    WHERE w.item_id = v.id AND w.account_id = ?1 AND w.watched = 1)) AS unwatched_count,
                EXISTS (SELECT 1 FROM item v JOIN watch_state w ON w.item_id = v.id AND w.account_id = ?1
                    WHERE v.parent_id = c.id AND w.position_ms > 0) AS in_progress,
                (SELECT MAX(vm.published_at) FROM item v JOIN item_metadata vm ON vm.item_id = v.id
                    AND vm.source = 'local' WHERE v.parent_id = c.id) AS last
            FROM item c
            WHERE c.kind = 'channel' AND {(id is null ? ReplicaRows.Browsed("c.id") : ReplicaRows.Seen("c.id"))}
                AND (?2 IS NULL AND EXISTS (SELECT 1 FROM item v WHERE v.parent_id = c.id) OR c.id = ?2)
                AND {ReplicaSearch.Candidates("fts_item", "item_id", "c.id", query ?? "", "?3")}
                    (?3 IS NULL OR instr(lower(c.parsed_title), lower(?3)) > 0)
            ORDER BY {(reversed ? OrderBy.Reversed(by) : by)}
            LIMIT ?4
            """, r =>
        {
            var total = (int)(ReplicaRows.Long(r, "video_count") ?? 0);
            var unwatched = (int)(ReplicaRows.Long(r, "unwatched_count") ?? 0);
            return new YouTubeChannel
            {
                Id = ReplicaRows.Id(r, "id"),
                LibraryId = ReplicaRows.Id(r, "library_id"),
                Title = r.GetString(r.GetOrdinal("parsed_title")),
                Overview = ReplicaRows.Text(r, "overview"),
                VideoCount = total,
                UnwatchedCount = unwatched,
                WatchStep = WatchSteps.Container(total, total - unwatched, ReplicaRows.Long(r, "in_progress") == 1),
                LastVideoOn = Day(ReplicaRows.Long(r, "last")),
                Audience = ReplicaRows.Known<Audience>(ReplicaRows.Text(r, "audience")),
                ShownAudience = ReplicaRows.Known<Audience>(ReplicaRows.Text(r, "shown_audience")) ?? Audience.Adults,
                AddedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "added_at")),
                PosterUrl = ReplicaRows.Text(r, "poster_url"),
            };
        }, profile, id, query, limit);
    }

    /// <summary>One page of videos with the profile's watch state, and where the next starts.</summary>
    internal static (List<YouTubeVideo> Rows, int? Next) Videos(SqliteConnection db, Guid profile, VideoFilter f)
    {
        var by = f.Sort switch
        {
            YouTubeVideoSort.Oldest => Oldest,
            YouTubeVideoSort.Title => "v.parsed_title COLLATE NOCASE, v.id",
            YouTubeVideoSort.Channel => $"c.parsed_title COLLATE NOCASE, c.id, {Newest}",
            YouTubeVideoSort.Length => "dur IS NULL, dur DESC, v.id",
            YouTubeVideoSort.Played => "w.last_played_at IS NULL, w.last_played_at DESC, v.id",
            null when f.Query is not null => "instr(lower(v.parsed_title), lower(?7)) != 1, v.parsed_title COLLATE NOCASE, v.id",
            _ => Newest,
        };
        var rows = db.Rows($"""
            SELECT v.id, v.library_id, v.parent_id, c.parsed_title AS channel_title, v.parsed_title, v.added_at,
                {ReplicaRows.Art("poster_url", "v.id")} AS poster_url,
                {ReplicaRows.Art("poster_url", "c.id")} AS channel_poster_url,
                (SELECT ms.overview FROM shown_metadata ms WHERE ms.item_id = v.id) AS overview,
                m.published_at, m.external_id,
                (SELECT f.duration_ms FROM {ReplicaRows.ItemFile} x JOIN media_file f ON f.id = x.media_file_id
                    WHERE x.item_id = v.id ORDER BY f.id LIMIT 1) AS dur,
                (SELECT t.height FROM {ReplicaRows.ItemFile} x JOIN track t ON t.media_file_id = x.media_file_id
                    WHERE x.item_id = v.id AND t.kind = 'video' ORDER BY x.media_file_id, t.stream_index LIMIT 1) AS height,
                COALESCE(w.watched, 0) AS watched, COALESCE(w.position_ms, 0) AS position_ms, w.last_played_at,
                {ReplicaRows.Unavailable("v.id")} AS unavailable
            {VideosFrom(f)} ORDER BY {(f.Reversed ? OrderBy.Reversed(by) : by)}
            LIMIT ?8 OFFSET ?9
            """, Video, f.Args(profile));
        return rows.Count > f.Limit ? (rows.GetRange(0, f.Limit), f.Offset + f.Limit) : (rows, null);
    }

    internal static int CountVideos(SqliteConnection db, Guid profile, VideoFilter f) =>
        (int)(db.Long($"SELECT COUNT(*) {VideosFrom(f)}", f.Args(profile)) ?? 0);

    /// <summary>
    /// What the channel's Play plays of the videos the profile browses: the newest with a resume
    /// position, watched or not, else the newest. Its id alone, so the order reads no video's row.
    /// </summary>
    internal static Guid? Play(SqliteConnection db, Guid profile, Guid channel)
    {
        var f = new VideoFilter { ChannelId = channel };
        return db.Rows($"SELECT v.id {VideosFrom(f)} ORDER BY COALESCE(w.position_ms, 0) > 0 DESC, {Newest} LIMIT 1",
            r => ReplicaRows.Id(r, "id")!.Value, f.Args(profile)).FirstOrDefault() is { } id ? id : null;
    }

    /// <summary>
    /// The channel's videos the profile browses just before and after the video in the Oldest sort;
    /// the video places them even when the profile does not browse it.
    /// </summary>
    internal static (Guid? Previous, Guid? Next) Neighbors(SqliteConnection db, Guid profile, Guid channel, Guid video) =>
        db.Rows($"""
            WITH o AS (SELECT v.id, LAG(v.id) OVER w AS prev, LEAD(v.id) OVER w AS next
                FROM item v LEFT JOIN item_metadata m ON m.item_id = v.id AND m.source = 'local'
                WHERE v.kind = 'video' AND v.parent_id = ?2 AND (v.id = ?3 OR {ReplicaRows.Browsed("v.id")})
                WINDOW w AS (ORDER BY {Oldest}))
            SELECT prev, next FROM o WHERE id = ?3
            """, r => (ReplicaRows.Id(r, "prev"), ReplicaRows.Id(r, "next")), profile, channel, video).FirstOrDefault();

    /// <summary>Every video of the channel, as its unwatched count counts them.</summary>
    internal static List<Guid> VideoIds(SqliteConnection db, Guid channel) =>
        db.Rows("SELECT id FROM item WHERE kind = 'video' AND parent_id = ?1", r => ReplicaRows.Id(r, "id")!.Value, channel);

    private static string VideosFrom(VideoFilter f) => $"""
        FROM item v JOIN item c ON c.id = v.parent_id
            LEFT JOIN item_metadata m ON m.item_id = v.id AND m.source = 'local'
            LEFT JOIN watch_state w ON w.item_id = v.id AND w.account_id = ?1
        WHERE v.kind = 'video'
            AND {(f.Open ? ReplicaRows.Seen("v.id") : ReplicaRows.Browsed("v.id"))}
            AND (?2 IS NULL OR v.parent_id = ?2) AND (?3 IS NULL OR v.id = ?3)
            AND (NOT ?4 OR COALESCE(w.watched, 0) = 0)
            AND (NOT ?5 OR v.id IN (SELECT item_id FROM favorite WHERE account_id = ?1))
            AND (?6 IS NULL OR {ReplicaRows.InIds("v.id", "?6")})
            AND {ReplicaSearch.Candidates("fts_item", "item_id", "v.id", f.Query ?? "", "?7")}
                (?7 IS NULL OR instr(lower(v.parsed_title), lower(?7)) > 0)
        """;

    private static YouTubeVideo Video(SqliteDataReader r)
    {
        var watched = ReplicaRows.Long(r, "watched") == 1;
        var position = ReplicaRows.Long(r, "position_ms") ?? 0;
        var duration = ReplicaRows.Long(r, "dur");
        return new YouTubeVideo
        {
            Id = ReplicaRows.Id(r, "id"),
            LibraryId = ReplicaRows.Id(r, "library_id"),
            ChannelId = ReplicaRows.Id(r, "parent_id"),
            ChannelTitle = ReplicaRows.Text(r, "channel_title"),
            Title = r.GetString(r.GetOrdinal("parsed_title")),
            Overview = ReplicaRows.Text(r, "overview"),
            DurationMs = duration,
            PublishedOn = Day(ReplicaRows.Long(r, "published_at")),
            SourceUrl = ReplicaRows.Text(r, "external_id") is { } external ? "https://www.youtube.com/watch?v=" + Uri.EscapeDataString(external) : null,
            Height = (int?)ReplicaRows.Long(r, "height"),
            Watched = watched,
            PositionMs = position,
            WatchStep = WatchSteps.Title(watched, position, duration),
            LastPlayedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "last_played_at")),
            AddedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "added_at")),
            Unavailable = ReplicaRows.Long(r, "unavailable") == 1 ? true : null,
            PosterUrl = ReplicaRows.Text(r, "poster_url"),
            ChannelPosterUrl = ReplicaRows.Text(r, "channel_poster_url"),
        };
    }

    /// <summary>The UTC calendar day of an instant, as the API's dates read.</summary>
    private static Date? Day(long? ms)
    {
        if (ms is not { } value) return null;
        var day = DateTimeOffset.FromUnixTimeMilliseconds(value).UtcDateTime;
        return new Date(day.Year, day.Month, day.Day);
    }
}
