using Microsoft.Data.Sqlite;
using Microsoft.Kiota.Abstractions;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Sync;

/// <summary>
/// Replica rows as the generated types the screens read, field for field as the server's responses
/// carry them for the same rows. Every read here binds the active profile at ?1, and a condition
/// passed in binds its own arguments from ?2.
/// </summary>
internal static class ReplicaRows
{
    /// <summary>Each file of each edition of an item, as columns item_id, edition_id and media_file_id: a table to read FROM under an alias.</summary>
    internal const string ItemFile = "(SELECT fe.item_id, fef.edition_id, fef.media_file_id FROM edition fe JOIN edition_file fef ON fef.edition_id = fe.id)";

    /// <summary>
    /// Every item the profile may open, the way the server's AudienceFor decides: for a read of the
    /// whole library, where one pass over the view beats a lookup per item.
    /// </summary>
    internal const string SeenBy = "IN (SELECT item_id FROM profile_item_open WHERE account_id = ?1)";

    /// <summary>Every item the profile browses, as the server's BrowseAudienceFor decides; for a whole-library read as <see cref="SeenBy"/>.</summary>
    internal const string BrowsedBy = "IN (SELECT item_id FROM profile_item WHERE account_id = ?1)";

    /// <summary>
    /// listItems' order over `item i`: the sort title, then season and episode numbers.
    /// </summary>
    internal static readonly string TitleOrder = $"{SortTitle("i")} COLLATE NOCASE, i.season_number, i.episode_number, i.id";

    /// <summary>
    /// Movies, shows, seasons and episodes as listItems answers them, over `item i` and its
    /// `shown_metadata m`; a read adds its own condition on `i`.
    /// </summary>
    private static readonly string ItemSql = $"""
        SELECT {Art("poster_url", "i.id")} AS poster_url, {Art("backdrop_url", "i.id")} AS backdrop_url,
            i.id, i.library_id, i.parent_id, i.kind, i.parsed_title, i.sort_title, i.parsed_year, i.season_number,
            i.episode_number, i.added_at, i.audience, i.shown_audience, m.item_id IS NOT NULL AS described,
            m.provider, m.provider_id, m.status, m.title, m.overview, m.release_date, m.runtime_minutes,
            m.content_rating, m.poster_path, m.backdrop_path, sh.id AS show_id,
            COALESCE(NULLIF(sm.title, ''), sh.parsed_title) AS show_title, {Unavailable("i.id")} AS unavailable
        FROM item i LEFT JOIN shown_metadata m ON m.item_id = i.id
            LEFT JOIN item sp ON sp.id = i.parent_id AND i.kind = 'episode'
            LEFT JOIN item sh ON sh.id = CASE i.kind WHEN 'season' THEN i.parent_id WHEN 'episode' THEN sp.parent_id END
            LEFT JOIN shown_metadata sm ON sm.item_id = sh.id
        WHERE i.kind IN ('movie', 'show', 'season', 'episode')
        """;

    /// <summary>
    /// watch_state with runtime_ms, what the server steps each state by (edition.ResumeRuntimeOf):
    /// the runtime of the edition it names, else of the default edition. A table to read FROM in
    /// place of watch_state for <see cref="WatchState"/>.
    /// </summary>
    internal static readonly string WatchStateTable =
        $"(SELECT w.*, {Runtime($"COALESCE(w.edition_id, {WatchActions.DefaultEdition("w.item_id")})")} AS runtime_ms FROM watch_state w)";

    /// <summary>The ratings that make a movie or show kids' content when no audience is set, as the server's item.KidsRatings.</summary>
    private static readonly Dictionary<ItemKind, string[]> KidsRatings = new()
    {
        [ItemKind.Movie] = ["G"],
        [ItemKind.Show] = ["TV-Y", "TV-Y7", "TV-G"],
    };

    /// <summary>
    /// Whether the profile may open the item in id, as the server's AudienceFor decides. Correlated,
    /// so the view decides that item alone: for a lookup of a few items, never a read of all. Qualify
    /// id by its table's alias.
    /// </summary>
    internal static string Seen(string id, string profile = "?1") => Visible(id, "profile_item_open", profile);

    /// <summary>Whether the profile browses the item in id, as the server's BrowseAudienceFor decides; correlated as <see cref="Seen"/>.</summary>
    internal static string Browsed(string id, string profile = "?1") => Visible(id, "profile_item", profile);

    private static string Visible(string id, string view, string profile) =>
        $"EXISTS (SELECT 1 FROM {view} vis WHERE vis.account_id = {profile} AND vis.item_id = {id})";

    /// <summary>The column profile_art names for item key, as the profile at ?1 is shown it.</summary>
    internal static string Art(string column, string key) => $"(SELECT {column} FROM profile_art WHERE account_id = ?1 AND item_id = {key})";

    /// <summary>Whether every file of the item in id is missing, as the server's unavailable; one with none is not.</summary>
    internal static string Unavailable(string id) => $"""
        (SELECT COUNT(*) > 0 AND COUNT(*) = COUNT(uf.missing_at) FROM {ItemFile} ux
            JOIN media_file uf ON uf.id = ux.media_file_id WHERE ux.item_id = {id})
        """;

    /// <summary>edition.RuntimeOf: the runtime of the edition in id, else its largest file's; NULL when neither is known.</summary>
    internal static string Runtime(string id) => $"""
        (SELECT COALESCE(re.runtime_ms, (SELECT rf.duration_ms FROM edition_file ref JOIN media_file rf ON rf.id = ref.media_file_id
                WHERE ref.edition_id = re.id ORDER BY rf.size_bytes DESC, rf.id LIMIT 1))
            FROM edition re WHERE re.id = {id})
        """;

    /// <summary>What alias sorts by: a movie or show its sort title, else the title shown; anything else its parsed title.</summary>
    internal static string SortTitle(string alias) => $"""
        CASE WHEN {alias}.kind IN ('movie', 'show') THEN COALESCE({alias}.sort_title,
            (SELECT st.title FROM shown_metadata st WHERE st.item_id = {alias}.id), {alias}.parsed_title)
            ELSE {alias}.parsed_title END
        """;

    /// <summary>`column IN` the ids of the <see cref="Json"/> bound at param: the one way to bind a list of ids.</summary>
    internal static string InIds(string column, string param) => $"{column} IN (SELECT unhex(value, '-') FROM json_each({param}))";

    /// <summary>The argument for <see cref="InIds"/>: a JSON array of the ids' text, which unhex turns back into their bytes.</summary>
    internal static string Json(IEnumerable<Guid> ids) => "[" + string.Join(",", ids.Select(id => $"\"{id}\"")) + "]";

    /// <summary>The catalog items condition keeps, each with its genres and the art the profile is shown.</summary>
    internal static List<Item> Items(SqliteConnection db, Guid profile, string condition, params object?[] args)
    {
        var rows = db.Rows($"{ItemSql} AND {condition}", Item, [profile, .. args]).OfType<Item>().ToList();
        var genres = Genres(db, rows.Select(i => i.Id!.Value));
        foreach (var item in rows) item.Genres = genres.GetValueOrDefault(item.Id!.Value) ?? [];
        return rows;
    }

    /// <summary>The catalog items of ids the profile may open, in the order of ids, each once.</summary>
    internal static List<Item> ItemsByIds(SqliteConnection db, Guid profile, IEnumerable<Guid> ids)
    {
        var list = ids.Distinct().ToList();
        var found = Items(db, profile, $"{InIds("i.id", "?2")} AND {Seen("i.id")}", Json(list)).ToDictionary(i => i.Id!.Value);
        return [.. list.Where(found.ContainsKey).Select(id => found[id])];
    }

    /// <summary>
    /// The profile's watch states, as listWatchStates answers them, of the items it may open: of ids,
    /// or every one.
    /// </summary>
    internal static List<WatchState> WatchStates(SqliteConnection db, Guid profile, IEnumerable<Guid>? ids = null) =>
        ids is null
            ? db.Rows($"SELECT * FROM {WatchStateTable} ws WHERE ws.account_id = ?1 AND ws.item_id {SeenBy}", WatchState, profile)
            : db.Rows($"SELECT * FROM {WatchStateTable} ws WHERE ws.account_id = ?1 AND {InIds("ws.item_id", "?2")} AND {Seen("ws.item_id")}",
                WatchState, profile, Json(ids));

    /// <summary>A row of <see cref="WatchStateTable"/>, its step the server's for it.</summary>
    internal static WatchState WatchState(SqliteDataReader r)
    {
        var watched = Long(r, "watched") == 1;
        var position = Long(r, "position_ms") ?? 0;
        return new WatchState
        {
            ItemId = Id(r, "item_id"),
            PositionMs = position,
            EditionId = Id(r, "edition_id"),
            Watched = watched,
            PlayCount = (int)(Long(r, "play_count") ?? 0),
            LastPlayedAt = Instant(Long(r, "last_played_at")),
            ChangedAt = Instant(Long(r, "changed_at")),
            WatchStep = WatchSteps.Title(watched, position, Long(r, "runtime_ms")),
        };
    }

    /// <summary>A person row's id, name, tmdb_id, profile_path and headshot_url.</summary>
    internal static Person Person(SqliteDataReader r) => new()
    {
        Id = Id(r, "id"),
        Name = r.GetString(r.GetOrdinal("name")),
        TmdbId = Long(r, "tmdb_id"),
        ProfilePath = Text(r, "profile_path"),
        HeadshotUrl = Text(r, "headshot_url"),
    };

    /// <summary>The replica's instants are Unix milliseconds.</summary>
    internal static DateTimeOffset? Instant(long? ms) => ms is { } value ? DateTimeOffset.FromUnixTimeMilliseconds(value) : null;

    /// <summary>A value of a column the generated enum names; null for one this build does not know.</summary>
    internal static T? Known<T>(string? value) where T : struct, Enum =>
        value is not null && Enum.TryParse<T>(value, ignoreCase: true, out var known) && string.Equals(known.ToString(), value, StringComparison.OrdinalIgnoreCase)
            ? known
            : null;

    internal static long? Long(SqliteDataReader r, string column) => r.GetValue(r.GetOrdinal(column)) is long value ? value : null;

    internal static Guid? Id(SqliteDataReader r, string column) => r.GetValue(r.GetOrdinal(column)) is byte[] { Length: 16 } bytes ? Sql.Id(bytes) : null;

    /// <summary>An empty text is absent, as the server leaves it out.</summary>
    internal static string? Text(SqliteDataReader r, string column) => r.GetValue(r.GetOrdinal(column)) is string { Length: > 0 } text ? text : null;

    /// <summary>Null for a kind this build does not know.</summary>
    private static Item? Item(SqliteDataReader r)
    {
        if (Known<ItemKind>(Text(r, "kind")) is not { } kind) return null;
        // The replica carries neither audit instant; nothing reads them.
        var added = Instant(Long(r, "added_at"));
        var item = new Item
        {
            Id = Id(r, "id"),
            LibraryId = Id(r, "library_id"),
            ParentId = Id(r, "parent_id"),
            ShowId = Id(r, "show_id"),
            ShowTitle = Text(r, "show_title"),
            Kind = kind,
            ParsedTitle = r.GetString(r.GetOrdinal("parsed_title")),
            ParsedYear = (int?)Long(r, "parsed_year"),
            SeasonNumber = (int?)Long(r, "season_number"),
            EpisodeNumber = (int?)Long(r, "episode_number"),
            Metadata = Long(r, "described") == 1 ? Metadata(r) : null,
            AddedAt = added,
            CreatedAt = added,
            ModifiedAt = added,
            Unavailable = Long(r, "unavailable") == 1 ? true : null,
            PosterUrl = Text(r, "poster_url"),
            BackdropUrl = Text(r, "backdrop_url"),
        };
        if (kind is ItemKind.Movie or ItemKind.Show)
        {
            item.SortTitle = Text(r, "sort_title");
            item.Audience = Known<Audience>(Text(r, "audience"));
            item.ShownAudience = Known<Audience>(Text(r, "shown_audience"));
            item.KidsContent = item.Audience is { } audience ? audience == Audience.Kids : KidsRatings[kind].Contains(Text(r, "content_rating"));
        }
        return item;
    }

    private static ItemMetadata Metadata(SqliteDataReader r) => new()
    {
        Provider = Known<ItemMetadata_provider>(Text(r, "provider")),
        ProviderId = Long(r, "provider_id"),
        Status = Text(r, "status") is { } status ? Known<ItemMetadata_status>(status) : ItemMetadata_status.Unmatched,
        Title = Text(r, "title"),
        Overview = Text(r, "overview"),
        ReleaseDate = Day(Text(r, "release_date")),
        RuntimeMinutes = (int?)Long(r, "runtime_minutes"),
        ContentRating = Text(r, "content_rating"),
        PosterPath = Shown(Text(r, "poster_path")),
        BackdropPath = Shown(Text(r, "backdrop_path")),
    };

    /// <summary>An image path as the server shows it to all but an admin: TMDB's (`/name`) whole, one in the server's own store by its file name.</summary>
    private static string? Shown(string? path) => path is null || path.StartsWith('/') ? path : path.Split('/')[^1];

    /// <summary>A release date the server sends only when it reads as a calendar day.</summary>
    private static Date? Day(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", out var day) ? new Date(day.Year, day.Month, day.Day) : null;

    /// <summary>Each item's genres by name, as the server reads them.</summary>
    private static Dictionary<Guid, List<Genre>> Genres(SqliteConnection db, IEnumerable<Guid> ids) =>
        db.Rows($"""
            SELECT ig.item_id, g.id, g.name, g.tmdb_id FROM genre g JOIN shown_genre ig ON ig.genre_id = g.id
            WHERE {InIds("ig.item_id", "?1")} ORDER BY g.name
            """, r => (Item: Id(r, "item_id")!.Value, Genre: new Genre { Id = Id(r, "id"), Name = r.GetString(2), TmdbId = Long(r, "tmdb_id") }), Json(ids))
            .GroupBy(g => g.Item).ToDictionary(g => g.Key, g => g.Select(x => x.Genre).ToList());
}
