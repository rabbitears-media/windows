using Microsoft.Data.Sqlite;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Music.MusicRig;

namespace RabbitEars.Core.Tests.Music;

/// <summary>
/// The music and YouTube rows the screens read, written as a sync would: Radiohead's In Rainbows
/// (1 to 13), A Moon Shaped Pool (2, 21) and undated Demos (3, 31), Björk's Homogenic (4, 41), and
/// Veritasium's and 3Blue1Brown's videos.
/// </summary>
internal static class MusicKit
{
    /// <summary>Midnight UTC of a day of December 2026, as a publish day is stored.</summary>
    public static long Day(int day) => new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    public static void Seed(SqliteConnection db)
    {
        db.Execute("INSERT INTO library (id, name, kind) VALUES (?1, 'Music', 'music'), (?2, 'YouTube', 'youtube')", Id(900), Id(910));
        Item(db, 500, "artist", "Radiohead", library: 900, added: 1);
        Item(db, 501, "artist", "Björk", library: 900, added: 2);
        Item(db, 1, "album", "In Rainbows", 500, 900, year: 2007, added: 10);
        Item(db, 2, "album", "A Moon Shaped Pool", 500, 900, year: 2016, added: 30);
        Item(db, 3, "album", "Demos", 500, 900, added: 20);
        Item(db, 4, "album", "Homogenic", 501, 900, year: 1997, added: 40);
        Song(db, 11, "15 Step", 1, disc: 1, track: 1);
        Song(db, 12, "Bodysnatchers", 1, disc: 1, track: 2);
        Song(db, 13, "MK 1", 1, disc: 2, track: 1);
        Song(db, 21, "Burn the Witch", 2, track: 1);
        Song(db, 31, "Creep (demo)", 3);
        Song(db, 41, "Hunter", 4, track: 1, codec: "mp3");
        Overview(db, 500, "English rock band.", poster: "local/500.jpg");
        foreach (var album in new[] { 1, 2, 3, 4 }) Overview(db, album, null, poster: $"local/{album}.jpg");
        var rock = Id(800);
        db.Execute("INSERT INTO genre (id, name) VALUES (?1, 'Rock'), (?2, 'Electronic')", rock, Id(801));
        db.Execute("INSERT INTO shown_genre (item_id, genre_id) VALUES (?1, ?2), (?3, ?2), (?4, ?5)", Id(500), rock, Id(1), Id(4), Id(801));

        Item(db, 600, "channel", "3Blue1Brown", library: 910, audience: "everyone", added: 1);
        Item(db, 601, "channel", "Veritasium", library: 910, audience: "everyone", added: 2);
        Video(db, 71, "Why boats float", 601, day: 28);
        Video(db, 72, "Older", 601, day: 20);
        Video(db, 73, "Half seen", 601, day: 10);
        Video(db, 74, "Gone", 601, day: 5, missing: true);
        Video(db, 75, "Pi", 600, day: 30);
        Overview(db, 601, null, poster: "local/601.jpg");
    }

    public static void Item(SqliteConnection db, int n, string kind, string title, int? parent = null, int library = 900, int? year = null,
        int? disc = null, int? track = null, long added = 1, string? audience = null) =>
        db.Execute("""
            INSERT INTO item (id, library_id, parent_id, kind, parsed_title, parsed_year, disc_number, track_number, added_at, explicit, audience, shown_audience)
            VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, 0, ?10, ?10)
            """, Id(n), Id(library), parent is { } p ? Id(p) : null, kind, title, year, disc, track, added, audience);

    public static void Song(SqliteConnection db, int n, string title, int album, int? disc = null, int? track = null, string codec = "flac", long length = 245_000)
    {
        Item(db, n, "song", title, album, disc: disc, track: track, added: n);
        File(db, n, length, "audio", codec);
    }

    public static void Video(SqliteConnection db, int n, string title, int channel, int day, bool missing = false)
    {
        Item(db, n, "video", title, channel, library: 910, added: n);
        db.Execute("INSERT INTO item_metadata (item_id, source, published_at) VALUES (?1, 'local', ?2)", Id(n), Day(day));
        File(db, n, 725_000, "video", "h264", missing);
    }

    /// <summary>One file of the item: an edition holding a media file with one track.</summary>
    public static void File(SqliteConnection db, int item, long length, string kind, string codec, bool missing = false)
    {
        var (edition, file) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        db.Execute("INSERT INTO edition (id, item_id) VALUES (?1, ?2)", edition, Id(item));
        db.Execute("INSERT INTO media_file (id, size_bytes, duration_ms, missing_at) VALUES (?1, 1, ?2, ?3)", file, length, missing ? 1 : null);
        db.Execute("INSERT INTO edition_file VALUES (?1, ?2)", edition, file);
        db.Execute("INSERT INTO track (id, media_file_id, stream_index, kind, codec, height) VALUES (?1, ?2, 0, ?3, ?4, ?5)",
            Guid.CreateVersion7(), file, kind, codec, kind == "video" ? 1080 : null);
    }

    public static void Overview(SqliteConnection db, int n, string? overview, string poster) =>
        db.Execute("INSERT INTO shown_metadata (item_id, status, overview, poster_path, poster_from) VALUES (?1, 'matched', ?2, ?3, 'local')", Id(n), overview, poster);

    /// <summary>The profile's watch state of an item.</summary>
    public static void Played(SqliteConnection db, int item, long position = 0, bool watched = false, long plays = 0, long lastPlayed = 0) =>
        db.Execute($"INSERT OR REPLACE INTO {ReplicaPeople.Stored("watch_state")} VALUES (?1, ?2, ?3, ?4, ?5, ?6, 1, NULL)",
            Profile, Id(item), position, watched, plays, lastPlayed == 0 ? null : lastPlayed);
}
