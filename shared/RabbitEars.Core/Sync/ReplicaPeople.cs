using Microsoft.Data.Sqlite;

namespace RabbitEars.Core.Sync;

/// <summary>
/// The replica's people as the active profile may see them. Sync writes each table that names a
/// person under a private name; the app reads a view of the table's own name that holds only
/// people account_visible pairs with the active profile, so no query, present or future, reads
/// anyone else. This file alone names the private tables, which PeopleVisibilityTests holds every
/// other source to.
/// </summary>
/// <remarks>
/// A row naming an unseen person in a `rows` column is left out; an unseen person in a `blank`
/// column reads NULL, in a `zero` column the nil id the server sends where schema 1 has no NULL.
/// Each view writes through to its table by INSTEAD OF triggers that keep a column's hidden value
/// unless the write changes it. SQLite has no UPSERT on a view, so a write to one inserts and
/// updates apart.
/// </remarks>
internal static class ReplicaPeople
{
    internal sealed record Filter(string[]? Rows = null, string[]? Blank = null, string[]? Zero = null, string? Only = null);

    /// <summary>The SQL function every connection answers with the active profile's id, or NULL with none.</summary>
    internal const string ViewerFunction = "active_profile";

    private static readonly string[] Editors = ["created_by", "modified_by"];

    internal static readonly IReadOnlyDictionary<string, Filter> Filters = new Dictionary<string, Filter>
    {
        ["account"] = new(Rows: ["id"], Blank: Editors),
        ["account_card"] = new(Rows: ["id"]),
        ["friend_card"] = new(Rows: ["id"]),
        ["account_visible"] = new(Rows: ["account_id"], Only: $"profile_id = {ViewerFunction}()"),
        ["household"] = new(Blank: ["adult_id", .. Editors], Only: $"id IN {Households}"),
        ["household_member"] = new(Rows: ["account_id"]),
        ["adult_link"] = new(Rows: ["a_id", "b_id"]),
        ["friendship"] = new(Rows: ["a_id", "b_id"]),
        ["friend_request"] = new(Rows: ["from_id"]),
        ["friend_request_in"] = new(Rows: ["from_id", "to_id"]),
        ["friend_request_decline"] = new(Rows: ["account_id"]),
        ["profile_offer"] = new(Rows: ["profile_id", "from_id"], Blank: ["to_id", .. Editors]),
        ["profile_offer_in"] = new(Rows: ["profile_id", "from_id", "to_id"]),
        ["profile_offer_decline"] = new(Rows: ["account_id"]),
        ["playlist_share"] = new(Rows: ["account_id"]),
        ["watch_state"] = new(Rows: ["account_id"]),
        ["favorite"] = new(Rows: ["account_id"]),
        ["favorite_playlist"] = new(Rows: ["account_id"]),
        ["favorite_collection"] = new(Rows: ["account_id"]),
        ["playlist_progress"] = new(Rows: ["account_id"]),
        ["collection_progress"] = new(Rows: ["account_id"]),
        ["show_progress"] = new(Rows: ["account_id"]),
        ["home_row"] = new(Rows: ["account_id"]),
        ["account_allow"] = new(Rows: ["account_id"]),
        ["download"] = new(Blank: ["account_id", .. Editors]),
        ["playlist"] = new(Blank: ["owner_id", .. Editors], Zero: ["account_id"]),
        ["playlist_entry"] = new(Blank: Editors),
        ["station"] = new(Blank: ["owner_id", .. Editors], Zero: ["account_id"]),
        ["occasion"] = new(Blank: Editors),
    };

    /// <summary>The name sync writes table under.</summary>
    internal static string Stored(string table) => Filters.ContainsKey(table) ? $"unfiltered_{table}" : table;

    /// <summary>
    /// Who the active profile sees: itself and whom account_visible pairs with it; with no profile
    /// active, the household's own profiles.
    /// </summary>
    private const string Seen = $"""
        (SELECT {ViewerFunction}() WHERE {ViewerFunction}() IS NOT NULL
            UNION ALL SELECT account_id FROM unfiltered_account_visible WHERE profile_id = {ViewerFunction}()
            UNION ALL SELECT id FROM unfiltered_account WHERE {ViewerFunction}() IS NULL)
        """;

    /// <summary>The households of whom the active profile sees.</summary>
    private const string Households = $"""
        (SELECT household_id FROM unfiltered_household_member WHERE account_id IN {Seen}
            UNION SELECT household_id FROM unfiltered_account WHERE id IN {Seen}
            UNION SELECT household_id FROM unfiltered_account_card WHERE id IN {Seen})
        """;

    /// <summary>The nil id, 00000000-0000-7000-8000-000000000000, which schema 1 sends for an owner where it has none.</summary>
    private const string NilId = "x'00000000000070008000000000000000'";

    /// <summary>Makes viewer answer <see cref="ViewerFunction"/> on the connection.</summary>
    internal static void Register(SqliteConnection db, Func<Guid?> viewer) =>
        db.CreateFunction(ViewerFunction, () => viewer() is { } id ? Sql.Bytes(id) : null, isDeterministic: false);

    /// <summary>
    /// Moves each filtered table that is still a table under its private name, then makes its view
    /// and triggers; a replica already moved is left as it is. The server's views name the tables,
    /// and keep naming them, so they read the filtered views. True when any moved.
    /// </summary>
    internal static bool Install(SqliteConnection db)
    {
        var tables = db.Rows("SELECT name FROM main.sqlite_schema WHERE type = 'table'", r => r.GetString(0)).ToHashSet();
        var moving = Filters.Keys.Where(tables.Contains).Order(StringComparer.Ordinal).ToList();
        if (moving.Count == 0) return false;
        db.Execute("PRAGMA legacy_alter_table = ON");
        try
        {
            foreach (var table in moving) db.Execute($"ALTER TABLE main.{table} RENAME TO {Stored(table)}");
            foreach (var table in moving) View(table, db);
        }
        finally
        {
            db.Execute("PRAGMA legacy_alter_table = OFF");
        }
        return true;
    }

    private static void View(string table, SqliteConnection db)
    {
        var filter = Filters[table];
        var raw = Stored(table);
        var columns = db.Rows("SELECT name, pk FROM pragma_table_info(?1, 'main') ORDER BY cid", r => (Name: r.GetString(0), Pk: r.GetInt64(1)), raw);
        var key = columns.Where(c => c.Pk > 0).OrderBy(c => c.Pk).Select(c => c.Name).ToList();
        var names = columns.Select(c => c.Name).ToList();
        var shown = names.Select(name =>
            filter.Blank?.Contains(name) == true ? $"CASE WHEN {name} IN {Seen} THEN {name} END AS {name}"
            : filter.Zero?.Contains(name) == true ? $"CASE WHEN {name} IN {Seen} THEN {name} ELSE {NilId} END AS {name}"
            : name);
        var conditions = (filter.Rows ?? []).Where(names.Contains).Select(c => $"({c} IS NULL OR {c} IN {Seen})")
            .Concat(filter.Only is { } only ? [only] : []).ToList();
        var matchesOld = string.Join(" AND ", key.Select(k => $"{k} = OLD.{k}"));
        var kept = names.Select(n => $"{n} = CASE WHEN NEW.{n} IS OLD.{n} THEN {n} ELSE NEW.{n} END");
        db.Execute($"""
            CREATE VIEW main.{table} AS SELECT {string.Join(", ", shown)} FROM {raw}
                {(conditions.Count == 0 ? "" : "WHERE " + string.Join(" AND ", conditions))};
            CREATE TRIGGER main.{table}_insert INSTEAD OF INSERT ON {table} BEGIN
                INSERT INTO {raw} ({string.Join(", ", names)}) VALUES ({string.Join(", ", names.Select(n => $"NEW.{n}"))});
            END;
            CREATE TRIGGER main.{table}_update INSTEAD OF UPDATE ON {table} BEGIN
                UPDATE {raw} SET {string.Join(", ", kept)} WHERE {matchesOld};
            END;
            CREATE TRIGGER main.{table}_delete INSTEAD OF DELETE ON {table} BEGIN
                DELETE FROM {raw} WHERE {matchesOld};
            END;
            """);
    }
}
