using Microsoft.Data.Sqlite;

namespace RabbitEars.Core.Sync;

/// <summary>
/// Search over the replica as the server's search matches: a case-insensitive substring of a
/// movie's or show's parsed or shown title, or of an episode's shown title, or of a person's name.
/// The full-text tables live in the replica file only, built when a snapshot is adopted and kept by
/// each diff. They narrow the candidates; the server's own instr(lower(…)) test decides, so
/// non-ASCII case folds as on the server. They index music's and YouTube's titles too, which narrow
/// those listings' matches. Each full-text row's rowid is kept against its id in a `…_key` table,
/// so a diff deletes the row by rowid where the unindexed id column could only be scanned.
/// </summary>
internal static class ReplicaSearch
{
    /// <summary>Trigrams match any substring of three characters or more.</summary>
    private const int Shortest = 3;

    /// <summary>Changed ids re-indexed per statement.</summary>
    private const int Chunk = 500;

    private const string Kinds = "i.kind IN ('movie', 'show', 'episode', 'artist', 'album', 'song', 'video', 'channel')";

    private const string Keys = """
        CREATE TABLE main.fts_item_key(fts_rowid INTEGER PRIMARY KEY, item_id BLOB NOT NULL UNIQUE);
        CREATE TABLE main.fts_person_key(fts_rowid INTEGER PRIMARY KEY, person_id BLOB NOT NULL UNIQUE);
        """;

    internal static void Build(SqliteConnection db)
    {
        db.Execute($"""
            CREATE VIRTUAL TABLE main.fts_item USING fts5(item_id UNINDEXED, parsed_title, title,
                tokenize = 'trigram', content = '', contentless_delete = 1, contentless_unindexed = 1);
            CREATE VIRTUAL TABLE main.fts_person USING fts5(person_id UNINDEXED, name,
                tokenize = 'trigram', content = '', contentless_delete = 1, contentless_unindexed = 1);
            {Keys}
            """);
        IndexItems(db, null);
        IndexPeople(db, null);
    }

    /// <summary>Indexes again a replica whose full-text tables predate their keys.</summary>
    internal static void Install(SqliteConnection db)
    {
        if (!ReplicaShown.Holds(db, "fts_item") || ReplicaShown.Holds(db, "fts_item_key")) return;
        db.Execute($"DELETE FROM fts_item; DELETE FROM fts_person; {Keys}");
        IndexItems(db, null);
        IndexPeople(db, null);
    }

    /// <summary>
    /// Re-indexes after a diff. changed holds, by table, the first key part of each row written or
    /// deleted; a changed server_info can change every shown title.
    /// </summary>
    internal static void Update(SqliteConnection db, IReadOnlyDictionary<string, List<object>> changed)
    {
        if (changed.ContainsKey("server_info"))
        {
            db.Execute("DELETE FROM fts_item; DELETE FROM fts_item_key");
            IndexItems(db, null);
        }
        else
        {
            // A server that ships no shown_metadata names a changed title by its metadata row alone.
            string[] titled = ReplicaShown.Holds(db, "shown_metadata", "view") ? ["item", "shown_metadata", "item_metadata"] : ["item", "shown_metadata"];
            foreach (var ids in titled.SelectMany(t => changed.GetValueOrDefault(t) ?? []).Distinct().Chunk(Chunk))
            {
                Unindex(db, "fts_item", "item_id", ids);
                IndexItems(db, ids);
            }
        }
        foreach (var ids in (changed.GetValueOrDefault("person") ?? []).Distinct().Chunk(Chunk))
        {
            Unindex(db, "fts_person", "person_id", ids);
            IndexPeople(db, ids);
        }
    }

    /// <summary>
    /// The movies, shows and episodes the query, bound at q, finds over `item i` and its
    /// `shown_metadata s`. A statement with positional parameters names q by its number: a named one
    /// takes the next free slot where it first appears, which a later ?N may share.
    /// </summary>
    internal static string Item(string query, string q = ":q") => $"""
        {Candidates("fts_item", "item_id", "i.id", query, q)} ({q} = ''
            OR i.kind IN ('movie', 'show') AND instr(lower(i.parsed_title), lower({q})) > 0
            OR i.kind IN ('movie', 'show', 'episode') AND instr(lower(s.title), lower({q})) > 0)
        """;

    /// <summary>The people the query, bound at q, finds over `person p`.</summary>
    internal static string Person(string query, string q = ":q") => $"{Candidates("fts_person", "person_id", "p.id", query, q)} instr(lower(p.name), lower({q})) > 0";

    /// <summary>
    /// The rows table finds for the query bound at q, quoted as one FTS5 string, which a trigram
    /// table reads as a substring, as a condition on id and its AND; none for a query too short to
    /// hold a trigram, which every row then meets.
    /// </summary>
    internal static string Candidates(string table, string key, string id, string query, string q = ":q") =>
        query.Length < Shortest ? "" : $"""{id} IN (SELECT {key} FROM {table} WHERE {table} MATCH '"' || replace({q}, '"', '""') || '"') AND""";

    /// <summary>Keys and indexes the titled items of ids, or every one.</summary>
    private static void IndexItems(SqliteConnection db, object[]? ids)
    {
        var only = ids is null ? "" : $" AND i.id IN ({Sql.Marks(ids.Length)})";
        db.Execute($"""
            INSERT INTO fts_item_key(item_id) SELECT i.id FROM item i WHERE {Kinds}{only};
            INSERT INTO fts_item(rowid, item_id, parsed_title, title)
            SELECT k.fts_rowid, i.id, i.parsed_title, s.title FROM fts_item_key k JOIN item i ON i.id = k.item_id
                LEFT JOIN shown_metadata s ON s.item_id = i.id WHERE {Kinds}{only}
            """, ids ?? []);
    }

    /// <summary>Keys and indexes the people of ids, or every one.</summary>
    private static void IndexPeople(SqliteConnection db, object[]? ids)
    {
        var only = ids is null ? "" : $" WHERE p.id IN ({Sql.Marks(ids.Length)})";
        db.Execute($"""
            INSERT INTO fts_person_key(person_id) SELECT p.id FROM person p{only};
            INSERT INTO fts_person(rowid, person_id, name)
            SELECT k.fts_rowid, p.id, p.name FROM fts_person_key k JOIN person p ON p.id = k.person_id{only}
            """, ids ?? []);
    }

    /// <summary>Takes ids out of table by rowid, through its key table, and out of the key table.</summary>
    private static void Unindex(SqliteConnection db, string table, string key, object[] ids)
    {
        var list = Sql.Marks(ids.Length);
        db.Execute($"""
            DELETE FROM {table} WHERE rowid IN (SELECT fts_rowid FROM {table}_key WHERE {key} IN ({list}));
            DELETE FROM {table}_key WHERE {key} IN ({list})
            """, ids);
    }
}
