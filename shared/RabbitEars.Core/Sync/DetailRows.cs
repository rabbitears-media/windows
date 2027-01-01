using Microsoft.Data.Sqlite;
using Microsoft.Kiota.Abstractions;
using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

/// <summary>An occasion in season and its first titles the profile browses, other than the one a page is of.</summary>
internal sealed record OccasionShelf(ActiveOccasion Occasion, List<Item> Items);

/// <summary>
/// The replica's reads a details page needs beyond the catalog's: the movies and episodes around a
/// title, the occasions in season that hold it, and the tracks of its files. Each binds the
/// profile at ?1, and a condition of its own binds from ?2.
/// </summary>
internal static class DetailRows
{
    /// <summary>The movies each related collection lists at most.</summary>
    internal const int RelatedLimit = 10;

    /// <summary>The titles in each occasion's row on a details page.</summary>
    internal const int ShelfLimit = 20;

    private const string Released = "COALESCE((SELECT md.release_date FROM shown_metadata md WHERE md.item_id = item.id), CAST(item.parsed_year AS TEXT))";

    /// <summary>collection.Order over `item`: by release date (a bare year before full dates of that year, undated last), then sort title.</summary>
    private static readonly string CollectionOrder = $"{Released} IS NULL, {Released}, {ReplicaRows.SortTitle("item")} COLLATE NOCASE, item.id";

    /// <summary>A movie's TMDB collection while the metadata settings use remote data, over `item`; the movie binds at ?2.</summary>
    private static readonly string Franchise = $"""
        FROM collection_movie cm JOIN item ON item.id = cm.item_id
        WHERE cm.collection_id = (SELECT x.collection_id FROM collection_movie x WHERE x.item_id = ?2 AND {ReplicaShown.UsesRemote})
        """;

    /// <summary>The episodes of the show of the episode bound at ?2, over `item` and its season `se`.</summary>
    private const string ShowEpisodes = """
        FROM item JOIN item se ON se.id = item.parent_id WHERE +item.kind = 'episode'
            AND se.parent_id = (SELECT ps.parent_id FROM item pe JOIN item ps ON ps.id = pe.parent_id WHERE pe.id = ?2)
        """;

    /// <summary>
    /// As getItemRelated answers for a movie (its collections and the films around it) or an
    /// episode (the episodes around it); null for any other kind.
    /// </summary>
    internal static ItemRelated? Related(SqliteConnection db, Guid profile, Guid id, ItemKind kind)
    {
        (Guid? Previous, Guid? Next) around;
        List<(Collection Collection, List<Guid> Movies)> collections = [];
        if (kind == ItemKind.Movie)
        {
            around = Neighbors(db, profile, id, Franchise, CollectionOrder);
            collections = Collections(db, profile, id);
        }
        else if (kind == ItemKind.Episode)
        {
            around = Neighbors(db, profile, id, ShowEpisodes, CatalogRows.EpisodeOrder);
        }
        else
        {
            return null;
        }
        var ids = new[] { around.Previous, around.Next }.OfType<Guid>().Concat(collections.SelectMany(c => c.Movies));
        var items = ReplicaRows.ItemsByIds(db, profile, ids).ToDictionary(i => i.Id!.Value);
        return new ItemRelated
        {
            Collections = [.. collections.Select(c => new RelatedCollection { Collection = c.Collection, Items = [.. c.Movies.Where(items.ContainsKey).Select(m => items[m])] })],
            Previous = around.Previous is { } p ? items.GetValueOrDefault(p) : null,
            Next = around.Next is { } n ? items.GetValueOrDefault(n) : null,
        };
    }

    /// <summary>The nearest item on each side of id among `from` (which aliases the candidates `item`) that the profile browses; the item itself places the window whether it browses it or not.</summary>
    private static (Guid? Previous, Guid? Next) Neighbors(SqliteConnection db, Guid profile, Guid id, string from, string order) =>
        db.Rows($"""
            WITH o AS (SELECT item.id, LAG(item.id) OVER w AS prev, LEAD(item.id) OVER w AS next {from}
                AND (item.id = ?2 OR {ReplicaRows.Browsed("item.id")})
                WINDOW w AS (ORDER BY {order}))
            SELECT prev, next FROM o WHERE id = ?2
            """, r => (ReplicaRows.Id(r, "prev"), ReplicaRows.Id(r, "next")), profile, id).FirstOrDefault();

    /// <summary>The collections the profile sees that hold the movie, by name, each with the ids of the other movies it browses nearest it; one with none is left out.</summary>
    private static List<(Collection Collection, List<Guid> Movies)> Collections(SqliteConnection db, Guid profile, Guid movie)
    {
        var held = db.Rows("SELECT collection_id FROM collection_movie WHERE item_id = ?1", r => ReplicaRows.Id(r, "collection_id")!.Value, movie);
        return [.. held.Select(c => CatalogRows.Collections(db, profile, c).FirstOrDefault())
            .OfType<Collection>()
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Id)
            .Select(c => (Collection: c, Movies: Around(db, profile, movie, c.Id!.Value)))
            .Where(c => c.Movies.Count > 0)];
    }

    /// <summary>
    /// collection.Repo.Around: the collection's other movies the profile browses nearest the movie,
    /// half before it and half after, a side short of its half giving the rest to the other.
    /// </summary>
    private static List<Guid> Around(SqliteConnection db, Guid profile, Guid movie, Guid collection)
    {
        var rows = db.Rows($"""
            SELECT item.id, {ReplicaRows.Browsed("item.id")} AS seen FROM collection_movie cm JOIN item ON item.id = cm.item_id
            WHERE cm.collection_id = ?2 ORDER BY {CollectionOrder}
            """, r => (Id: ReplicaRows.Id(r, "id")!.Value, Seen: ReplicaRows.Long(r, "seen") == 1), profile, collection);
        var others = new List<Guid>();
        var at = 0;
        foreach (var (id, seen) in rows)
        {
            if (id == movie) at = others.Count;
            else if (seen) others.Add(id);
        }
        var low = Math.Max(Math.Min(at - RelatedLimit / 2, others.Count - RelatedLimit), 0);
        return others.GetRange(low, Math.Min(RelatedLimit, others.Count - low));
    }

    /// <summary>The episodes of the show the profile may open that have a file on disk or none at all, in play order, as Shuffle queues them.</summary>
    internal static List<Guid> PlayableEpisodes(SqliteConnection db, Guid profile, Guid show) =>
        db.Rows($"""
            SELECT item.id {ShowEpisodesOf} AND {ReplicaRows.Seen("item.id")} AND NOT {ReplicaRows.Unavailable("item.id")} ORDER BY {CatalogRows.EpisodeOrder}
            """, r => ReplicaRows.Id(r, "id")!.Value, profile, show);

    private const string ShowEpisodesOf = "FROM item JOIN item se ON se.id = item.parent_id WHERE +item.kind = 'episode' AND se.parent_id = ?2";

    /// <summary>The item's files, largest first as listMediaFiles orders them, each with its tracks by stream and its chapters; the replica holds no path.</summary>
    internal static List<MediaFile> Files(SqliteConnection db, Guid item)
    {
        var tracks = db.Rows($"""
            SELECT t.* FROM track t WHERE t.media_file_id IN (SELECT media_file_id FROM {ReplicaRows.ItemFile} x WHERE x.item_id = ?1)
            ORDER BY t.media_file_id, t.stream_index
            """, r => (File: ReplicaRows.Id(r, "media_file_id")!.Value, Track: new Track
        {
            Id = ReplicaRows.Id(r, "id"),
            Kind = ReplicaRows.Known<TrackKind>(ReplicaRows.Text(r, "kind")),
            StreamIndex = (int?)ReplicaRows.Long(r, "stream_index"),
            Codec = ReplicaRows.Text(r, "codec"),
            Profile = ReplicaRows.Text(r, "profile"),
            Language = ReplicaRows.Text(r, "language"),
            Title = ReplicaRows.Text(r, "title"),
            Width = (int?)ReplicaRows.Long(r, "width"),
            Height = (int?)ReplicaRows.Long(r, "height"),
            HdrFormat = ReplicaRows.Known<HdrFormat>(ReplicaRows.Text(r, "hdr_format")),
            Channels = (int?)ReplicaRows.Long(r, "channels"),
            IsDefault = ReplicaRows.Long(r, "is_default") == 1,
            Forced = ReplicaRows.Long(r, "is_forced") == 1,
        }), item).ToLookup(t => t.File, t => t.Track);
        var chapters = db.Rows($"""
            SELECT c.* FROM chapter c WHERE c.media_file_id IN (SELECT media_file_id FROM {ReplicaRows.ItemFile} x WHERE x.item_id = ?1)
            ORDER BY c.media_file_id, c.position
            """, r => (File: ReplicaRows.Id(r, "media_file_id")!.Value, Chapter: new Chapter
        {
            Id = ReplicaRows.Id(r, "id"),
            Position = (int?)ReplicaRows.Long(r, "position"),
            StartMs = ReplicaRows.Long(r, "start_ms"),
            EndMs = ReplicaRows.Long(r, "end_ms"),
            Title = ReplicaRows.Text(r, "title"),
        }), item).ToLookup(c => c.File, c => c.Chapter);
        return [.. db.Rows($"""
            SELECT f.id, f.size_bytes, f.bitrate, f.duration_ms FROM media_file f
            WHERE f.id IN (SELECT media_file_id FROM {ReplicaRows.ItemFile} x WHERE x.item_id = ?1) ORDER BY f.size_bytes DESC, f.id
            """, r => new MediaFile
        {
            Id = ReplicaRows.Id(r, "id")!.Value,
            SizeBytes = ReplicaRows.Long(r, "size_bytes"),
            Bitrate = ReplicaRows.Long(r, "bitrate"),
            DurationMs = ReplicaRows.Long(r, "duration_ms"),
        }, item).Select(f =>
        {
            f.Tracks = [.. tracks[f.Id!.Value]];
            f.Chapters = [.. chapters[f.Id!.Value]];
            return f;
        })];
    }

    /// <summary>
    /// listActiveOccasions: the occasions in season on day that hold a title the profile browses,
    /// holding among them when given, nearest their anchor first, then by name, each with a random
    /// one of its phrases as its headline.
    /// </summary>
    internal static List<ActiveOccasion> ActiveOccasions(SqliteConnection db, Guid profile, DateOnly day, Guid? holding = null)
    {
        var holidays = db.Rows("SELECT key, day FROM holiday_date", r => (Key: r.GetString(0), Day: r.GetString(1)))
            .Select(h => (h.Key, Day: DateOnly.TryParseExact(h.Day, "yyyy-MM-dd", out var d) ? d : (DateOnly?)null))
            .Where(h => h.Day is not null).ToLookup(h => h.Key, h => h.Day!.Value);
        var phrases = db.Rows("SELECT occasion_id, phrase FROM occasion_phrase", r => (Id: ReplicaRows.Id(r, "occasion_id")!.Value, Phrase: r.GetString(1)))
            .ToLookup(p => p.Id, p => p.Phrase);
        var found = new List<(ActiveOccasion Occasion, int Distance)>();
        foreach (var o in db.Rows("SELECT * FROM occasion ORDER BY name, id", r => (
            Id: ReplicaRows.Id(r, "id")!.Value, Name: r.GetString(r.GetOrdinal("name")), Holiday: ReplicaRows.Text(r, "holiday"),
            Month: (int)(ReplicaRows.Long(r, "month") ?? 0), Day: (int)(ReplicaRows.Long(r, "day") ?? 0),
            Before: (int)(ReplicaRows.Long(r, "days_before") ?? 0), After: (int)(ReplicaRows.Long(r, "days_after") ?? 0),
            Colors: new[] { ReplicaRows.Text(r, "color1"), ReplicaRows.Text(r, "color2"), ReplicaRows.Text(r, "color3") },
            Wash: new OccasionWash
            {
                Strength = (int?)ReplicaRows.Long(r, "wash_strength"),
                Brightness = (int?)ReplicaRows.Long(r, "wash_brightness"),
                Sharpness = (int?)ReplicaRows.Long(r, "wash_sharpness"),
                Reach = (int?)ReplicaRows.Long(r, "wash_reach"),
            })))
        {
            var window = Window(day, o.Before, o.After, year => Anchor(year, o.Holiday is { } key ? holidays[key].ToList() : null, o.Month, o.Day));
            if (window is not { } w) continue;
            if (db.Long($"SELECT 1 FROM occasion_member m WHERE m.occasion_id = ?2 AND (?3 IS NULL OR m.item_id = ?3) AND {ReplicaRows.Browsed("m.item_id")} LIMIT 1",
                profile, o.Id, holding) is null) continue;
            var headlines = phrases[o.Id].ToList();
            found.Add((new ActiveOccasion
            {
                Id = o.Id,
                Name = o.Name,
                Headline = headlines.Count == 0 ? null : headlines[Random.Shared.Next(headlines.Count)],
                Colors = o.Colors[0] is null ? null : [o.Colors[0]!, o.Colors[1] ?? "", o.Colors[2] ?? ""],
                Wash = o.Wash,
                AnchorDate = Calendar(w.Anchor),
                FirstDate = Calendar(w.First),
                LastDate = Calendar(w.Last),
            }, w.Distance));
        }
        return [.. found.OrderBy(f => f.Distance).Select(f => f.Occasion)];
    }

    /// <summary>The first titles of each occasion of active that the profile browses, less the item excluded; an occasion left with none is left out.</summary>
    internal static List<OccasionShelf> OccasionShelves(SqliteConnection db, Guid profile, IEnumerable<ActiveOccasion> active, Guid? excluding) =>
        [.. active.Select(o => new OccasionShelf(o,
                [.. CatalogRows.OccasionMembers(db, profile, o.Id!.Value, ShelfLimit + 1, 0).Where(i => i.Id != excluding).Take(ShelfLimit)]))
            .Where(s => s.Items.Count > 0)];

    /// <summary>occasion.On: the window containing day of the occasion anchored each year by anchor; one may start or end in the year next to its anchor's.</summary>
    private static (DateOnly Anchor, DateOnly First, DateOnly Last, int Distance)? Window(DateOnly day, int before, int after, Func<int, DateOnly?> anchor)
    {
        for (var year = day.Year - 1; year <= day.Year + 1; year++)
        {
            if (anchor(year) is not { } a) continue;
            var (first, last) = (a.AddDays(-before), a.AddDays(after));
            if (first <= day && day <= last) return (a, first, last, Math.Abs(day.DayNumber - a.DayNumber));
        }
        return null;
    }

    /// <summary>A holiday's anchor in year is its date that year, none in a year without one; else the month and day, none in a year without that day.</summary>
    private static DateOnly? Anchor(int year, List<DateOnly>? holiday, int month, int day)
    {
        if (holiday is not null) return holiday.Cast<DateOnly?>().FirstOrDefault(d => d!.Value.Year == year);
        return month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : null;
    }

    private static Date Calendar(DateOnly day) => new(day.Year, day.Month, day.Day);
}
