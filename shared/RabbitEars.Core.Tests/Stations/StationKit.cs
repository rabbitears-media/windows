using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Sync;

namespace RabbitEars.Core.Tests.Stations;

/// <summary>Stations, programs and the titles they air, seeded into a replica of the current snapshot by SQL.</summary>
internal static class StationKit
{
    /// <summary>A clock that stands still at the given instant, in UTC.</summary>
    public static StillClock At(string utc) => new(DateTimeOffset.Parse(utc));

    public static Me AdultMe() => new() { ActiveProfileId = SyncKit.Admin, Profiles = [new Account { Id = SyncKit.Admin, Kind = AccountKind.Adult }] };

    public static Me KidMe() => new() { ActiveProfileId = SyncKit.Kid, Profiles = [new Account { Id = SyncKit.Kid, Kind = AccountKind.Kid }] };

    /// <summary>The snapshot's one movie, which the kid may browse.</summary>
    public static Guid Lantern => SyncKit.Started;

    /// <summary>Writes the replica and tells its followers what the body names.</summary>
    public static Task WriteAsync(SignedIn signedIn, Action<SqliteConnection, ReplicaChanges> body) => signedIn.Sync.Replica.WriteAsync(db =>
    {
        var changes = new ReplicaChanges();
        body(db, changes);
        return (0, changes);
    });

    public static Task<T> ReadAsync<T>(SignedIn signedIn, Func<SqliteConnection, T> body) => signedIn.Sync.Replica.ReadAsync(body);

    /// <summary>A movie of the snapshot's movies library.</summary>
    public static Guid Movie(SqliteConnection db, string title)
    {
        var id = Guid.CreateVersion7();
        db.Execute("INSERT INTO item (id, library_id, kind, parsed_title) SELECT ?1, library_id, 'movie', ?2 FROM item WHERE id = ?3", id, title, Lantern);
        return id;
    }

    /// <summary>A station on a playlist of its own, its row of the stations group named in changes.</summary>
    public static Guid Station(
        SqliteConnection db, ReplicaChanges changes, string name, string kind = "movies", Guid? owner = null, string visibility = "private",
        string timing = "hour", bool shuffled = false, string? rating = null)
    {
        var (id, playlist, who) = (Guid.CreateVersion7(), Guid.CreateVersion7(), owner ?? SyncKit.Admin);
        db.Execute("INSERT INTO playlist (id, account_id, owner_id, name, kind, created_at, modified_at, station_owned) VALUES (?1, ?2, ?2, ?3, ?4, 1, 1, 1)",
            playlist, who, name, kind);
        db.Execute("""
            INSERT INTO station (id, account_id, owner_id, playlist_id, name, shuffled, visibility, rating, created_at, modified_at, timing, household_id, owner_household_id)
            VALUES (?1, ?2, ?2, ?3, ?4, ?5, ?6, ?7, 1, 1, ?8, (SELECT household_id FROM account WHERE id = ?2), (SELECT household_id FROM account WHERE id = ?2))
            """, id, who, playlist, name, shuffled, visibility, rating, timing);
        changes.Add("station", new RowKey(id));
        return id;
    }

    public static Guid PlaylistOf(SqliteConnection db, Guid station) => db.Rows("SELECT playlist_id FROM station WHERE id = ?1", r => ReplicaRows.Id(r, "playlist_id")!.Value, station).Single();

    public static void Program(SqliteConnection db, ReplicaChanges changes, Guid station, Guid item, string starts, string ends)
    {
        var id = Guid.CreateVersion7();
        db.Execute("""
            INSERT INTO station_program (id, station_id, item_id, edition_id, entry_id, loop, position, starts_at, ends_at)
            VALUES (?1, ?2, ?3, ?4, ?5, 0, 0, ?6, ?7)
            """, id, station, item, Guid.CreateVersion7(), Guid.CreateVersion7(),
            DateTimeOffset.Parse(starts).ToUnixTimeMilliseconds(), DateTimeOffset.Parse(ends).ToUnixTimeMilliseconds());
        changes.Add("station_program", new RowKey(id));
    }

    /// <summary>The queue's touched rows, as "table key…", in the order the action named them.</summary>
    public static List<string> Touched(string folder)
    {
        using var db = Sql.Connect(Path.Combine(folder, Replica.QueueName));
        return db.Rows("SELECT table_name, key1, key2 FROM action_touch ORDER BY rowid", r => $"{r.GetString(0)} {r.GetValue(1)}{(r.IsDBNull(2) ? "" : " " + r.GetValue(2))}");
    }
}
