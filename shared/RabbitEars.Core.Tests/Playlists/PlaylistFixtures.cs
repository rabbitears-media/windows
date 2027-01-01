using System.Text.RegularExpressions;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Sync;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Playlists;

public static partial class PlaylistFixtures
{
    public static readonly string Base = $"/profiles/{Profile}/playlists";

    public static Guid P(int n) => Guid.Parse(Id(n));

    public static string Playlist(int n, string name, string kind = "movies", int count = 3, string access = "owner", bool smart = false, string extra = "") =>
        $$"""{"id":"{{Id(n)}}","name":"{{name}}","kind":"{{kind}}","itemCount":{{count}},"durationMs":22200000,"access":"{{access}}","smart":{{(smart ? "true" : "false")}},"shared":false,"profileId":"{{Id(1)}}"{{extra}}}""";

    /// <summary>A movie entry; its id is 1000 + n.</summary>
    public static string Entry(int n, string title, string kind = "movie", int itemCount = 1, string extra = "") =>
        $$"""{"id":"{{Id(1000 + n)}}","kind":"{{kind}}","itemId":"{{Id(n)}}","itemCount":{{itemCount}},"durationMs":6000000,"watchStep":0,"item":{{Item(n, title, kind)}}{{extra}}}""";

    /// <summary>A row of the play order standing for entry 1000 + entry.</summary>
    public static string Row(int entry, int item, string title) =>
        $$"""{"entryId":"{{Id(1000 + entry)}}","itemId":"{{Id(item)}}","editionId":"{{Id(900 + item)}}","kind":"movie","item":{{Item(item, title)}}}""";

    public static string Song(int n, string title) =>
        $$"""{"id":"{{Id(n)}}","title":"{{title}}","artistName":"Ann","albumTitle":"Hits","durationMs":180000}""";

    public static string MusicRow(int entry, int song, string title) =>
        $$"""{"entryId":"{{Id(1000 + entry)}}","itemId":"{{Id(song)}}","kind":"song","song":{{Song(song, title)}}}""";

    public static string Progress(int playlist, string status, int index, int count, int entry, int item) =>
        $$"""{"playlistId":"{{Id(playlist)}}","status":"{{status}}","index":{{index}},"count":{{count}},"entryId":"{{Id(1000 + entry)}}","itemId":"{{Id(item)}}"}""";

    /// <summary>Answers a paged listing from <paramref name="items"/>, honoring limit and offset.</summary>
    public static FakeServer Paged(this FakeServer server, string path, IReadOnlyList<string> items) =>
        server.On("GET", path, sent =>
        {
            var offset = Number(sent.Query, "offset");
            var limit = Number(sent.Query, "limit", 200);
            var slice = items.Skip(offset).Take(limit).ToArray();
            var next = offset + slice.Length < items.Count ? $",\"nextOffset\":{offset + slice.Length}" : "";
            return FakeServer.Answer(200, $$"""{"items":[{{string.Join(',', slice)}}],"total":{{items.Count}}{{next}}}""");
        });

    private static int Number(string query, string key, int fallback = 0) =>
        Regex.Match(query, $@"[?&]{key}=(\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : fallback;

    /// <summary>A title (50) of the given kind with one or two editions with files (901, 902) and a collection (60), for tests of adding.</summary>
    public static void SeedTitle(SignedIn signedIn, string itemKind = "movie", int editions = 1) =>
        signedIn.Sync.Replica.WriteAsync(db =>
        {
            db.Execute("INSERT INTO item (id, library_id, kind, parsed_title) SELECT ?1, library_id, ?2, 'Alien' FROM item LIMIT 1", P(50), itemKind);
            for (var e = 0; e < editions; e++)
            {
                db.Execute("INSERT INTO edition (id, item_id, tag, runtime_ms) VALUES (?1, ?2, ?3, ?4)", P(901 + e), P(50), e == 0 ? "Theatrical" : "Extended", e == 0 ? 6000000 : 8280000);
                db.Execute("INSERT INTO media_file (id) VALUES (?1)", P(950 + e));
                db.Execute("INSERT INTO edition_file (edition_id, media_file_id) VALUES (?1, ?2)", P(901 + e), P(950 + e));
            }
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Marvel')", P(60));
            return (0, ReplicaChanges.None);
        }).GetAwaiter().GetResult();

    /// <summary>The entries of every playlist as (item, collection, edition).</summary>
    public static List<(Guid? Item, Guid? Collection, Guid? Edition)> Added(SignedIn signedIn) =>
        signedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT item_id, collection_id, edition_id FROM playlist_entry ORDER BY rank",
            r => ((Guid?)ReplicaRows.Id(r, "item_id"), (Guid?)ReplicaRows.Id(r, "collection_id"), (Guid?)ReplicaRows.Id(r, "edition_id")))).GetAwaiter().GetResult();

    /// <summary>A title of the snapshot's library with one edition that has a file, as the plays of a playlist need.</summary>
    public static Guid SeedTitle(Microsoft.Data.Sqlite.SqliteConnection db, string title, string kind = "movie", long runtimeMs = 6_000_000, Guid? parent = null, int? number = null)
    {
        var (id, edition, file) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        db.Execute("INSERT INTO item (id, library_id, parent_id, kind, parsed_title, episode_number, track_number) SELECT ?1, library_id, ?2, ?3, ?4, ?5, ?5 FROM item WHERE id = ?6",
            id, parent, kind, title, number, RabbitEars.Core.Tests.Sync.SyncKit.Started);
        db.Execute("INSERT INTO edition (id, item_id, runtime_ms) VALUES (?1, ?2, ?3)", edition, id, runtimeMs);
        db.Execute("INSERT INTO media_file (id) VALUES (?1)", file);
        db.Execute("INSERT INTO edition_file (edition_id, media_file_id) VALUES (?1, ?2)", edition, file);
        return id;
    }

    /// <summary>A playlist with an entry of each item, ranked in the order given; the owner is the admin unless another is named.</summary>
    public static Guid SeedList(Microsoft.Data.Sqlite.SqliteConnection db, string name, string kind = "movies", Guid? owner = null, bool smart = false, params Guid[] items)
    {
        var id = Guid.CreateVersion7();
        var who = owner ?? RabbitEars.Core.Tests.Sync.SyncKit.Admin;
        db.Execute("INSERT INTO playlist (id, account_id, owner_id, name, kind, station_owned, created_at, modified_at) VALUES (?1, ?2, ?2, ?3, ?4, 0, 1, 1)", id, who, name, kind);
        if (smart) db.Execute("INSERT INTO smart_list (id, playlist_id, created_at) VALUES (?1, ?2, 1)", Guid.CreateVersion7(), id);
        for (var i = 0; i < items.Length; i++)
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, ?4, 1)", Guid.CreateVersion7(), id, items[i], $"a{i}");
        return id;
    }

    public static void SeedShare(Microsoft.Data.Sqlite.SqliteConnection db, Guid playlist, Guid account, string access) =>
        db.Execute("INSERT INTO playlist_share (playlist_id, account_id, access, created_at) VALUES (?1, ?2, ?3, 1)", playlist, account, access);
}
