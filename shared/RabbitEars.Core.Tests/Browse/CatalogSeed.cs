using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Browse;

/// <summary>
/// A signed-in profile of the current set's household, and catalog rows written straight into its
/// replica for the screens that read it. Ids are <see cref="B.Id"/>'s.
/// </summary>
internal static class R
{
    public static readonly Guid Movies = Guid.Parse("01a2d45c-7102-7cb2-8f13-b116e2d817de");

    public static readonly Guid Tv = Guid.Parse("01a2d45c-7104-7195-82a6-b9a23fb7a2db");

    /// <summary>The set's admin, or its kid, browsing; the admin may hide kids' content.</summary>
    public static SignedIn SignIn(FakeServer? server = null, bool kid = false, bool hideKids = false, TimeProvider? time = null, IEnumerable<string>? features = null)
    {
        var profile = kid ? Kid : Admin;
        var signedIn = (server ?? new FakeServer()).SignIn(new Me
        {
            ActiveProfileId = profile,
            Profiles = [new Account { Id = profile, Name = "Me", Kind = kid ? AccountKind.Kid : AccountKind.Adult, HideKidsContent = hideKids }],
        }, features, time: time);
        if (hideKids) Write(signedIn, db => db.Execute($"UPDATE {ReplicaPeople.Stored("account")} SET hide_kids_content = 1 WHERE id = ?1", Admin)).Wait();
        return signedIn;
    }

    /// <summary>Writes body in one commit; the followers hear it as a change to each row of changed.</summary>
    public static Task Write(SignedIn signedIn, Action<SqliteConnection> body, params (string Table, object[] Key)[] changed) =>
        signedIn.Sync.Replica.WriteAsync(db =>
        {
            body(db);
            var changes = new ReplicaChanges();
            foreach (var (table, key) in changed) changes.Add(table, new RowKey(key));
            return (0, changes);
        });

    /// <summary>Takes every catalog row out, for a screen to read only what a test writes.</summary>
    public static void Clear(SqliteConnection db) =>
        db.Execute("DELETE FROM item; DELETE FROM shown_metadata; DELETE FROM shown_genre; DELETE FROM edition; DELETE FROM edition_file;");

    /// <summary>A movie or show n, added n minutes into 2026, with its shown title, year, rating, and audience as marked and shown.</summary>
    public static Guid Title(SqliteConnection db, int n, string kind, string title, int? year = null, string audience = "adults", string? rating = null,
        int? minutes = null, long? addedAt = null)
    {
        db.Execute("INSERT INTO item (id, library_id, kind, parsed_title, parsed_year, added_at, audience, shown_audience) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?7)",
            B.Id(n), kind == "show" ? Tv : Movies, kind, title, year, addedAt ?? Added(n), audience);
        db.Execute("INSERT INTO shown_metadata (item_id, provider, status, title, runtime_minutes, content_rating) VALUES (?1, 'tmdb', 'matched', ?2, ?3, ?4)",
            B.Id(n), title, minutes, rating);
        return B.Id(n);
    }

    public static Guid Movie(SqliteConnection db, int n, string title, int? year = null, string audience = "adults", string? rating = null) =>
        Title(db, n, "movie", title, year, audience, rating, 100);

    public static Guid Show(SqliteConnection db, int n, string title, string audience = "adults", string? rating = null) =>
        Title(db, n, "show", title, null, audience, rating, 45);

    /// <summary>A season of show, and an episode of it per number from first.</summary>
    public static Guid Season(SqliteConnection db, int n, int show, int number, params int[] episodes)
    {
        db.Execute("INSERT INTO item (id, library_id, parent_id, kind, parsed_title, season_number, added_at) VALUES (?1, ?2, ?3, 'season', ?4, ?5, ?6)",
            B.Id(n), Tv, B.Id(show), $"Season {number}", number, Added(n));
        foreach (var (e, at) in episodes.Select((e, at) => (e, at)))
        {
            db.Execute("INSERT INTO item (id, library_id, parent_id, kind, parsed_title, episode_number, added_at) VALUES (?1, ?2, ?3, 'episode', ?4, ?5, ?6)",
                B.Id(e), Tv, B.Id(n), $"Episode {at + 1}", at + 1, Added(e));
            db.Execute("INSERT INTO shown_metadata (item_id, provider, status, title, runtime_minutes) VALUES (?1, 'tmdb', 'matched', ?2, 30)", B.Id(e), $"Episode {at + 1}");
        }
        return B.Id(n);
    }

    public static void State(SqliteConnection db, int item, bool watched = false, long positionMs = 0, long? lastPlayed = null, Guid? profile = null, Guid? edition = null) =>
        db.Execute($"""
            INSERT OR REPLACE INTO {ReplicaPeople.Stored("watch_state")} (account_id, item_id, position_ms, watched, play_count, last_played_at, changed_at, edition_id)
            VALUES (?1, ?2, ?3, ?4, ?4, ?5, COALESCE(?5, 0), ?6)
            """, profile ?? Admin, B.Id(item), positionMs, watched, lastPlayed, edition);

    public static void Genre(SqliteConnection db, int genre, string name, params int[] items)
    {
        db.Execute("INSERT OR IGNORE INTO genre (id, name) VALUES (?1, ?2)", B.Id(genre), name);
        foreach (var item in items) db.Execute("INSERT INTO shown_genre VALUES (?1, ?2)", B.Id(item), B.Id(genre));
    }

    /// <summary>A star on item n, or on collection or playlist n in table, made at.</summary>
    public static void Favorite(SqliteConnection db, int item, Guid? profile = null, long at = 1, string table = "favorite") =>
        db.Execute($"INSERT INTO {ReplicaPeople.Stored(table)} VALUES (?1, ?2, ?3)", profile ?? Admin, B.Id(item), at);

    /// <summary>Person n, in the cast of each of items.</summary>
    public static void Person(SqliteConnection db, int n, string name, string? headshot, params int[] items)
    {
        db.Execute("INSERT INTO person (id, tmdb_id, name, headshot_url) VALUES (?1, ?2, ?3, ?4)", B.Id(n), n, name, headshot);
        foreach (var item in items)
            db.Execute("INSERT INTO credit (id, item_id, person_id, kind, position) VALUES (?1, ?2, ?3, 'cast', 0)", Guid.CreateVersion7(), B.Id(item), B.Id(n));
    }

    /// <summary>Indexes every title and person for search again, as a diff's apply does for what it writes.</summary>
    public static void Index(SqliteConnection db) =>
        ReplicaSearch.Update(db, new Dictionary<string, List<object>>
        {
            ["server_info"] = [],
            ["person"] = db.Rows("SELECT id FROM person", r => (object)ReplicaRows.Id(r, "id")!.Value),
        });

    /// <summary>Collection n holding movies.</summary>
    public static void Collection(SqliteConnection db, int n, string name, params int[] movies)
    {
        db.Execute("INSERT INTO collection (id, tmdb_id, name, overview) VALUES (?1, ?2, ?3, ?4)", B.Id(n), n, name, $"About {name}.");
        foreach (var movie in movies) db.Execute("INSERT INTO collection_movie VALUES (?1, ?2)", B.Id(n), B.Id(movie));
    }

    private static long Added(int n) => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(n).ToUnixTimeMilliseconds();
}
