using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

/// <summary>
/// Stations and their programs from the replica, as getStation, listStations and listStationSchedule
/// answer them for the profile at ?1. Days and time ranges are read in the server's zone, as it reads
/// them.
/// </summary>
internal static class StationRows
{
    /// <summary>time.Weekday's order, as station_day numbers the days.</summary>
    internal static readonly Weekday[] Weekdays =
        [Weekday.Sunday, Weekday.Monday, Weekday.Tuesday, Weekday.Wednesday, Weekday.Thursday, Weekday.Friday, Weekday.Saturday];

    private const string Select = """
        SELECT s.id, s.playlist_id, p.kind, s.name, s.owner_id = ?1 AS mine, s.shuffled, s.visibility, s.timing, s.rating,
            s.created_at, s.modified_at, s.created_by, s.modified_by,
            EXISTS (SELECT 1 FROM smart_list l WHERE l.playlist_id = s.playlist_id) AS smart
        """;

    /// <summary>The station at ?2 if the profile sees it: correlated, so one station never reads the view of all.</summary>
    private const string Visible = """
        FROM station s JOIN playlist p ON p.id = s.playlist_id
        WHERE s.id = ?2 AND EXISTS (SELECT 1 FROM profile_station v WHERE v.account_id = ?1 AND v.station_id = s.id)
        """;

    /// <summary>
    /// The stations the profile sees, by name, of one kind or any, each with what is on at now unless
    /// onAir is false. A kind this build does not know drops its station.
    /// </summary>
    internal static List<Station> Stations(
        SqliteConnection db, Guid profile, DateTimeOffset now, TimeZoneInfo zone, PlaylistKind? kind = null, bool onAir = true) =>
        Fill(db, profile, db.Rows($"""
            {Select} FROM station s JOIN playlist p ON p.id = s.playlist_id
            WHERE s.id IN (SELECT station_id FROM profile_station WHERE account_id = ?1) AND (?2 IS NULL OR p.kind = ?2)
            ORDER BY s.name COLLATE NOCASE, s.id
            """, Row, profile, kind?.ToString().ToLowerInvariant()), now, zone, onAir);

    /// <summary>
    /// The stations the profile owns and sees, by name, with only what a list of names shows: id, name,
    /// kind and smart. A kind this build does not know drops its station.
    /// </summary>
    internal static List<Station> Own(SqliteConnection db, Guid profile) =>
        db.Rows("""
            SELECT s.id, s.name, p.kind,
                EXISTS (SELECT 1 FROM smart_list l WHERE l.playlist_id = s.playlist_id) AS smart
            FROM station s JOIN playlist p ON p.id = s.playlist_id
            WHERE s.owner_id = ?1 AND s.id IN (SELECT station_id FROM profile_station WHERE account_id = ?1)
            ORDER BY s.name COLLATE NOCASE, s.id
            """, r => ReplicaRows.Known<PlaylistKind>(ReplicaRows.Text(r, "kind")) is { } kind
                ? new Station { Id = ReplicaRows.Id(r, "id"), Name = r.GetString(r.GetOrdinal("name")), Kind = kind, Mine = true, Smart = ReplicaRows.Long(r, "smart") == 1 }
                : null, profile).OfType<Station>().ToList();

    /// <summary>The station, or null when the profile may not see it.</summary>
    internal static Station? Get(SqliteConnection db, Guid profile, Guid id, DateTimeOffset now, TimeZoneInfo zone) =>
        Fill(db, profile, db.Rows($"{Select} {Visible}", Row, profile, id), now, zone, true).FirstOrDefault();

    /// <summary>The programs overlapping the server's day of now that the profile may see, by start; null when it may not see the station.</summary>
    internal static List<StationProgram>? Schedule(SqliteConnection db, Guid profile, Guid station, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (db.Long($"SELECT EXISTS (SELECT 1 {Visible})", profile, station) != 1) return null;
        var day = TimeZoneInfo.ConvertTime(now, zone).Date;
        return Programs(db, profile, station, "sp.ends_at > ?3 AND sp.starts_at < ?4 ORDER BY sp.starts_at, sp.id",
            Midnight(day, zone).ToUnixTimeMilliseconds(), Midnight(day.AddDays(1), zone).ToUnixTimeMilliseconds());
    }

    /// <summary>
    /// station.Schedule.Open: inside a window of the days and ranges, where no days is every day, no
    /// ranges all day, and a range ending at or before its start runs past midnight from the day it
    /// starts on.
    /// </summary>
    internal static bool Open(IReadOnlyList<int> days, IReadOnlyList<(int From, int To)> times, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (days.Count == 0 && times.Count == 0) return true;
        IReadOnlyList<(int From, int To)> ranges = times.Count == 0 ? [(0, 0)] : times;
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        // Yesterday's ranges may run into today; later days open after now.
        foreach (var offset in new[] { -1, 0 })
        {
            if (days.Count > 0 && !days.Contains((int)today.AddDays(offset).DayOfWeek)) continue;
            foreach (var (from, to) in ranges)
                if (Midnight(today.AddDays(offset).AddMinutes(from), zone) <= now && now < Midnight(today.AddDays(to <= from ? offset + 1 : offset).AddMinutes(to), zone))
                    return true;
        }
        return false;
    }

    /// <summary>"HH:mm" of a minute of the day.</summary>
    internal static string Clock(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    /// <summary>The instant the zone's wall clock reads local; a time it skips or repeats takes the standard offset.</summary>
    private static DateTimeOffset Midnight(DateTime local, TimeZoneInfo zone)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, zone.GetUtcOffset(unspecified));
    }

    private static Station? Row(SqliteDataReader r)
    {
        if (ReplicaRows.Known<PlaylistKind>(ReplicaRows.Text(r, "kind")) is not { } kind) return null;
        var rating = ReplicaRows.Text(r, "rating");
        return new Station
        {
            Id = ReplicaRows.Id(r, "id"),
            PlaylistId = ReplicaRows.Id(r, "playlist_id"),
            Kind = kind,
            Name = r.GetString(r.GetOrdinal("name")),
            Mine = ReplicaRows.Long(r, "mine") == 1,
            Order = ReplicaRows.Long(r, "shuffled") == 1 ? StationOrder.Random : StationOrder.Playlist,
            Visibility = ReplicaRows.Known<StationVisibility>(ReplicaRows.Text(r, "visibility")),
            Timing = ReplicaRows.Known<StationTiming>(ReplicaRows.Text(r, "timing")),
            Rating = rating,
            Smart = ReplicaRows.Long(r, "smart") == 1,
            CreatedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "created_at")),
            ModifiedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "modified_at")),
            CreatedBy = ReplicaRows.Id(r, "created_by"),
            ModifiedBy = ReplicaRows.Id(r, "modified_by"),
        };
    }

    private static List<Station> Fill(SqliteConnection db, Guid profile, List<Station?> rows, DateTimeOffset now, TimeZoneInfo zone, bool onAir)
    {
        var stations = rows.OfType<Station>().ToList();
        foreach (var station in stations)
        {
            var id = station.Id!.Value;
            var days = db.Rows("SELECT weekday FROM station_day WHERE station_id = ?1 ORDER BY weekday", r => (int)r.GetInt64(0), id);
            var times = db.Rows("SELECT id, from_minute, to_minute FROM station_time WHERE station_id = ?1 ORDER BY from_minute, to_minute, id",
                r => (Id: ReplicaRows.Id(r, "id"), From: (int)r.GetInt64(1), To: (int)r.GetInt64(2)), id);
            station.Days = [.. days.Where(d => d is >= 0 and < 7).Select(d => (Weekday?)Weekdays[d])];
            station.Times = [.. times.Select(t => new StationTimeRange { Id = t.Id, From = Clock(t.From), To = Clock(t.To) })];
            // A cover of a title shows while the title is in the station's playlist and the profile may browse it.
            var cover = db.Rows($"""
                SELECT c.id FROM cover c WHERE c.station_id = ?2 AND (c.item_id IS NULL
                    OR EXISTS (SELECT 1 FROM playlist_entry e WHERE e.playlist_id = ?3 AND e.item_id = c.item_id) AND {ReplicaRows.Browsed("c.item_id")})
                """, r => ReplicaRows.Id(r, "id"), profile, id, station.PlaylistId).FirstOrDefault();
            station.ImageUrl = cover is { } version ? $"/api/v2/stations/{id}/image?v={version}" : null;
            if (onAir) station.OnAir = OnAir(db, profile, id, Open(days, [.. times.Select(t => (t.From, t.To))], now, zone), now);
        }
        return stations;
    }

    /// <summary>StationService.OnAir: what is on and the ten after it, of what the profile may see; with nothing on, open tells a gap from off schedule.</summary>
    private static StationOnAir OnAir(SqliteConnection db, Guid profile, Guid station, bool open, DateTimeOffset now)
    {
        var at = now.ToUnixTimeMilliseconds();
        var on = Programs(db, profile, station, "sp.starts_at <= ?3 AND sp.ends_at > ?3 ORDER BY sp.starts_at DESC LIMIT 1", at).FirstOrDefault();
        var upNext = Programs(db, profile, station, "sp.starts_at > ?3 ORDER BY sp.starts_at LIMIT 10", at);
        return new StationOnAir
        {
            Status = on is not null ? StationStatus.On_air : open ? StationStatus.Between_programs : StationStatus.Off_schedule,
            Now = on,
            PositionMs = on is null ? null : at - on.StartsAt!.Value.ToUnixTimeMilliseconds(),
            Next = upNext.FirstOrDefault(),
            UpNext = upNext,
        };
    }

    /// <summary>
    /// The station's programs the profile may browse that condition keeps, in its order, each filled
    /// as a play-order row is; it binds ?3 on as arguments. A program whose title is gone is left out.
    /// </summary>
    private static List<StationProgram> Programs(SqliteConnection db, Guid profile, Guid station, string condition, params object?[] arguments)
    {
        var rows = db.Rows($"""
            SELECT sp.item_id, sp.edition_id, sp.starts_at, sp.ends_at, i.kind,
                CASE WHEN i.kind IN ('season', 'episode') THEN (SELECT CASE WHEN up.kind = 'season' THEN up.parent_id ELSE up.id END
                    FROM item up WHERE up.id = i.parent_id) END AS show_id
            FROM station_program sp JOIN item i ON i.id = sp.item_id
            WHERE sp.station_id = ?2 AND {ReplicaRows.Browsed("sp.item_id")} AND {condition}
            """, r => (Item: ReplicaRows.Id(r, "item_id")!.Value, Edition: ReplicaRows.Id(r, "edition_id")!.Value,
                Starts: ReplicaRows.Long(r, "starts_at")!.Value, Ends: ReplicaRows.Long(r, "ends_at")!.Value,
                Kind: ReplicaRows.Known<PlaylistEntryKind>(ReplicaRows.Text(r, "kind")), Show: ReplicaRows.Id(r, "show_id")),
            [profile, station, .. arguments]);
        var films = rows.Where(r => r.Kind is not null && r.Kind != PlaylistEntryKind.Song && r.Kind != PlaylistEntryKind.Video).ToList();
        var items = ReplicaRows.ItemsByIds(db, profile, films.Select(r => r.Item).Concat(films.Select(r => r.Show).OfType<Guid>())).ToDictionary(i => i.Id!.Value);
        var songs = Songs(db, profile, rows.Where(r => r.Kind == PlaylistEntryKind.Song).Select(r => r.Item));
        var videos = Videos(db, profile, rows.Where(r => r.Kind == PlaylistEntryKind.Video).Select(r => r.Item));
        var programs = new List<StationProgram>();
        foreach (var row in rows)
        {
            if (row.Kind is not { } kind) continue;
            var program = new StationProgram
            {
                ItemId = row.Item,
                EditionId = row.Edition,
                EditionName = CatalogRows.EditionName(db, row.Item, row.Edition),
                Kind = kind,
                StartsAt = ReplicaRows.Instant(row.Starts),
                EndsAt = ReplicaRows.Instant(row.Ends),
                DurationMs = row.Ends - row.Starts,
            };
            switch (kind)
            {
                case PlaylistEntryKind.Song when songs.TryGetValue(row.Item, out var song):
                    program.Song = song;
                    break;
                case PlaylistEntryKind.Video when videos.TryGetValue(row.Item, out var video):
                    program.Video = video;
                    break;
                case not (PlaylistEntryKind.Song or PlaylistEntryKind.Video) when items.TryGetValue(row.Item, out var item):
                    program.Item = item;
                    program.Show = row.Show is { } show && items.TryGetValue(show, out var found) ? found : null;
                    break;
                default:
                    continue;
            }
            programs.Add(program);
        }
        return programs;
    }

    private static Dictionary<Guid, MusicSong> Songs(SqliteConnection db, Guid profile, IEnumerable<Guid> ids)
    {
        var only = ids.Distinct().ToList();
        return only.Count == 0 ? [] : MusicRows.Songs(db, profile, new MusicFilter { Only = only, Limit = only.Count }).Rows.ToDictionary(s => s.Id!.Value);
    }

    // shortcut: a station's video holds what a program shows (title, channel, art), not a full listing's
    // fields; the YouTube domain's row reader replaces it when it takes this over.
    private static Dictionary<Guid, YouTubeVideo> Videos(SqliteConnection db, Guid profile, IEnumerable<Guid> ids) =>
        ids.Any() ? db.Rows($"""
            SELECT v.id, v.parsed_title, c.parsed_title AS channel_title, {ReplicaRows.Art("poster_url", "v.id")} AS poster_url
            FROM item v JOIN item c ON c.id = v.parent_id
            WHERE v.kind = 'video' AND {ReplicaRows.InIds("v.id", "?2")}
            """, r => new YouTubeVideo
        {
            Id = ReplicaRows.Id(r, "id"),
            Title = r.GetString(1),
            ChannelTitle = ReplicaRows.Text(r, "channel_title"),
            PosterUrl = ReplicaRows.Text(r, "poster_url"),
        }, profile, ReplicaRows.Json(ids)).ToDictionary(v => v.Id!.Value) : [];
}
