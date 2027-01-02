using Microsoft.Data.Sqlite;

namespace RabbitEars.Core.Sync;

/// <summary>
/// What the server shows of each item, read from the synced shown_* tables. A snapshot without
/// them ships views that hold the same rows; each missing table becomes a view of its name over
/// those, so every read runs unchanged on either snapshot. Each snapshot is a file of its own, so a
/// later one that ships the tables keeps them.
/// </summary>
internal static class ReplicaShown
{
    /// <summary>Each shown table by the select of the shipped view that holds its rows.</summary>
    private static readonly (string Table, string Select)[] Fallbacks =
    [
        ("shown_metadata", """
            SELECT item_id, provider, provider_id, status, title, overview, release_date, runtime_minutes, content_rating,
                poster_path, backdrop_path, external_id, poster_from, backdrop_from FROM item_shown
            """),
        ("shown_genre", "SELECT DISTINCT item_id, genre_id FROM item_genre_shown"),
        ("shown_keyword", "SELECT item_id, keyword_id FROM item_keyword_shown"),
    ];

    /// <summary>The column of sync_state for when the replica last caught up, in Unix milliseconds; null in one kept from before it.</summary>
    internal const string SyncedAt = "synced_at INTEGER";

    /// <summary>
    /// Whether the server shows its TMDB metadata: every source and mode but local only, which a
    /// server naming neither uses.
    /// </summary>
    internal const string UsesRemote = """
        (SELECT NOT (COALESCE(s.metadata_source, 'local') = 'local' AND COALESCE(s.metadata_mode, 'only') = 'only')
            FROM (SELECT 1) LEFT JOIN server_info s ON s.id = 1)
        """;

    /// <summary>
    /// Each credit the server shows, with credit's columns, to read FROM under an alias. TMDB alone
    /// names credits, so all show while the server shows its metadata (<see cref="UsesRemote"/>).
    /// </summary>
    internal const string ShownCredits = $"(SELECT c.* FROM credit c WHERE {UsesRemote})";

    /// <summary>Makes a view of each shown table the replica lacks; one it holds, as a table or view, is left as it is.</summary>
    internal static void Install(SqliteConnection db)
    {
        foreach (var (table, select) in Fallbacks)
            if (!Holds(db, table)) db.Execute($"CREATE VIEW main.{table} AS {select}");
    }

    internal static bool Holds(SqliteConnection db, string name, string? type = null) =>
        db.Long("SELECT count(*) FROM main.sqlite_schema WHERE name = ?1 AND type = COALESCE(?2, type)", name, type) > 0;

    /// <summary>
    /// The library's own objects in a replica file, over whatever it already holds: when it last
    /// caught up, its people's filtered views, the stand-ins of shown tables and skip segments, and
    /// the search index's keys. True when people moved.
    /// </summary>
    internal static bool InstallOwn(SqliteConnection db)
    {
        var state = db.Rows("SELECT name FROM pragma_table_info('sync_state', 'main')", r => r.GetString(0));
        if (state.Count > 0 && !state.Contains("synced_at")) db.Execute($"ALTER TABLE main.sync_state ADD COLUMN {SyncedAt}");
        Install(db);
        ReplicaSkipSegments.Install(db);
        ReplicaRuns.Install(db);
        var moved = ReplicaPeople.Install(db);
        ReplicaSearch.Install(db);
        return moved;
    }
}

/// <summary>
/// What a snapshot from a server older than 0.60.0 lacks for Skip Intro and Skip Credits, put in
/// so every read runs unchanged on it: media_segment as an empty table of its name, and account's
/// intro_skip and credits_skip as NULL columns, which read as a profile that never chose. Runs
/// before account moves under its private name; one already moved without them fails
/// <see cref="Replica.DropOutdated"/>, so a snapshot replaces it.
/// </summary>
internal static class ReplicaSkipSegments
{
    internal static void Install(SqliteConnection db)
    {
        if (!ReplicaShown.Holds(db, "media_segment"))
            db.Execute("""
                CREATE TABLE main.media_segment (id BLOB, media_file_id BLOB, kind TEXT, start_ms INTEGER, end_ms INTEGER,
                    source TEXT, PRIMARY KEY (id))
                """);
        if (!ReplicaShown.Holds(db, "account", "table")) return;
        var columns = db.Rows("SELECT name FROM pragma_table_info('account', 'main')", r => r.GetString(0));
        foreach (var column in new[] { "intro_skip", "credits_skip" }.Except(columns))
            db.Execute($"ALTER TABLE main.account ADD COLUMN {column} TEXT");
    }
}

/// <summary>
/// What a snapshot from a server older than 0.65.0 lacks for runs and the subtitle mode, put in so
/// every read runs unchanged on it: show_progress as an empty table of its name, and account's
/// subtitle_mode as a NULL column, which reads as the default. Runs before account moves under its
/// private name; one already moved without it fails <see cref="Replica.DropOutdated"/>, so a
/// snapshot replaces it.
/// </summary>
internal static class ReplicaRuns
{
    internal static void Install(SqliteConnection db)
    {
        if (!ReplicaShown.Holds(db, "show_progress"))
            db.Execute("""
                CREATE TABLE main.show_progress (account_id BLOB, show_id BLOB, item_id BLOB, seq INTEGER, started_at INTEGER,
                    changed_at INTEGER, PRIMARY KEY (account_id, show_id))
                """);
        if (!ReplicaShown.Holds(db, "account", "table")) return;
        if (!db.Rows("SELECT name FROM pragma_table_info('account', 'main')", r => r.GetString(0)).Contains("subtitle_mode"))
            db.Execute("ALTER TABLE main.account ADD COLUMN subtitle_mode TEXT");
    }
}
