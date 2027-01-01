using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

/// <summary>item.MusicFilter: null is no constraint, and a null sort is the listing's default.</summary>
internal sealed record MusicFilter
{
    /// <summary>A limit that reads every row.</summary>
    internal const int All = int.MaxValue - 1;

    public Guid? ArtistId { get; init; }

    public Guid? AlbumId { get; init; }

    public Guid? GenreId { get; init; }

    public Guid? Id { get; init; }

    /// <summary>Only these; null is no constraint.</summary>
    public IReadOnlyCollection<Guid>? Only { get; init; }

    public MusicAlbumSort? AlbumSort { get; init; }

    public MusicSongSort? SongSort { get; init; }

    /// <summary>Songs album by album, oldest album first and undated last, as an artist's Play plays them.</summary>
    public bool AlbumsOldestFirst { get; init; }

    /// <summary>Only the profile's favorites; the server's listings take no such filter.</summary>
    public bool Favorites { get; init; }

    public bool Reversed { get; init; }

    /// <summary>A title holding this, as search matches; a title starting with it first unless a sort is asked for.</summary>
    public string? Query { get; init; }

    public int Limit { get; init; } = 100;

    public int Offset { get; init; }

    /// <summary>The arguments every statement here binds: ?1 the profile, then ?2 to ?10 as these.</summary>
    internal object?[] Args(Guid profile) =>
        [profile, ArtistId, AlbumId, GenreId, Favorites, Limit + 1, Offset, Id, Only is null ? null : ReplicaRows.Json(Only), Query];
}

/// <summary>
/// The music listings as the server's item.Repo pages them (Artists, Albums, Songs) over the
/// replica, for the profile bound at ?1: what profile_item lets it hear, counted clean while it is
/// a kid.
/// </summary>
internal static class MusicRows
{
    private static readonly string ArtistOrder = $"{SortKey("a")}, a.id";

    /// <summary>Whether a kid hears song `song`: it is not explicit.</summary>
    private static string CleanSong(string song) => $"{song}.explicit = 0";

    /// <summary>Whether a kid hears album `album`: a song of it is clean.</summary>
    private static string CleanAlbum(string album) => $"EXISTS (SELECT 1 FROM item cs WHERE cs.parent_id = {album}.id AND cs.explicit = 0)";

    /// <summary>
    /// Each artist by `item_id`, with its albums and songs, and those a kid hears; a song of the
    /// artist on another artist's album counts. A table to read FROM under an alias.
    /// </summary>
    internal static readonly string ArtistTable = $"""
        (SELECT a.id AS item_id,
            {ArtistAlbums("a", clean: false)} AS album_count, {ArtistSongs("a", clean: false)} AS song_count,
            {ArtistAlbums("a", clean: true)} AS clean_album_count, {ArtistSongs("a", clean: true)} AS clean_song_count
        FROM item a WHERE a.kind = 'artist')
        """;

    /// <summary>
    /// Each album by `item_id`, with its artist's name, its songs and their length, those a kid
    /// hears, and whether every song has a lossless audio track. A table to read FROM under an alias.
    /// </summary>
    internal static readonly string AlbumTable = $"""
        (SELECT al.id AS item_id, ar.parsed_title AS artist_name,
            (SELECT COUNT(*) FROM item s WHERE s.parent_id = al.id) AS song_count,
            {AlbumLength("al", clean: false)} AS duration_ms,
            (SELECT COUNT(*) FROM item s WHERE s.parent_id = al.id AND {CleanSong("s")}) AS clean_song_count,
            {AlbumLength("al", clean: true)} AS clean_duration_ms,
            (EXISTS (SELECT 1 FROM item s WHERE s.parent_id = al.id) AND NOT EXISTS (SELECT 1 FROM item s
                WHERE s.parent_id = al.id AND NOT EXISTS (SELECT 1 FROM {ReplicaRows.ItemFile} x
                    JOIN track t ON t.media_file_id = x.media_file_id
                    WHERE x.item_id = s.id AND t.kind = 'audio'
                        AND (t.codec IN ('flac', 'alac', 'wavpack') OR substr(t.codec, 1, 4) = 'pcm_'))))
                AS lossless
        FROM item al JOIN item ar ON ar.id = al.parent_id WHERE al.kind = 'album')
        """;

    /// <summary>
    /// Each song by `item_id`, with its album's title and artist, its performer and their name, its
    /// first file's length, its year or its album's, its first audio codec and whether every file
    /// is missing. A table to read FROM under an alias.
    /// </summary>
    internal static readonly string SongTable = $"""
        (SELECT s.id AS item_id, al.parsed_title AS album_title, al.parent_id AS album_artist_id,
            COALESCE(s.artist_id, al.parent_id) AS performer_id,
            COALESCE(pa.parsed_title, ar.parsed_title) AS artist_name,
            (SELECT f.duration_ms FROM {ReplicaRows.ItemFile} x JOIN media_file f ON f.id = x.media_file_id
                WHERE x.item_id = s.id ORDER BY f.id LIMIT 1) AS duration_ms,
            COALESCE(s.parsed_year, al.parsed_year) AS year,
            (SELECT t.codec FROM {ReplicaRows.ItemFile} x JOIN track t ON t.media_file_id = x.media_file_id
                WHERE x.item_id = s.id AND t.kind = 'audio' ORDER BY x.media_file_id, t.stream_index LIMIT 1) AS codec,
            {ReplicaRows.Unavailable("s.id")} AS unavailable
        FROM item s JOIN item al ON al.id = s.parent_id JOIN item ar ON ar.id = al.parent_id
            LEFT JOIN item pa ON pa.id = s.artist_id
        WHERE s.kind = 'song')
        """;

    private static string ArtistAlbums(string artist, bool clean) =>
        $"(SELECT COUNT(*) FROM item al WHERE al.parent_id = {artist}.id AND al.kind = 'album'{(clean ? $" AND {CleanAlbum("al")}" : "")})";

    private static string ArtistSongs(string artist, bool clean)
    {
        var kept = clean ? $" AND {CleanSong("s")}" : "";
        return $"""
            ((SELECT COUNT(*) FROM item al JOIN item s ON s.parent_id = al.id
                WHERE al.parent_id = {artist}.id AND +s.kind = 'song'{kept})
            + (SELECT COUNT(*) FROM item s JOIN item al ON al.id = s.parent_id
                WHERE s.artist_id = {artist}.id AND +s.kind = 'song' AND al.parent_id IS NOT {artist}.id{kept}))
            """;
    }

    private static string AlbumLength(string album, bool clean) => $"""
        (SELECT COALESCE(SUM(f.duration_ms), 0) FROM item s JOIN {ReplicaRows.ItemFile} x ON x.item_id = s.id
            JOIN media_file f ON f.id = x.media_file_id WHERE s.parent_id = {album}.id{(clean ? $" AND {CleanSong("s")}" : "")})
        """;

    internal static (List<MusicArtist> Rows, int? Next) Artists(SqliteConnection db, Guid profile, MusicFilter f)
    {
        var (rows, next) = Page(db, profile, f, $"""
            SELECT a.id, a.library_id, a.parsed_title, a.sort_title, a.added_at,
                {ReplicaRows.Art("poster_url", "a.id")} AS poster_url,
                CASE WHEN k.mode THEN m.clean_album_count ELSE m.album_count END AS album_count,
                CASE WHEN k.mode THEN m.clean_song_count ELSE m.song_count END AS song_count
            {ArtistsFrom(f)} ORDER BY {Order(f, "a", ArtistOrder)}
            """, Artist);
        var extras = Extras(db, rows.Select(a => a.Id!.Value));
        foreach (var artist in rows)
            (artist.Overview, artist.Genres) = (extras.Overviews.GetValueOrDefault(artist.Id!.Value), extras.Genres(artist.Id.Value));
        return (rows, next);
    }

    internal static int CountArtists(SqliteConnection db, Guid profile, MusicFilter f) => Count(db, profile, f, ArtistsFrom(f));

    internal static (List<MusicAlbum> Rows, int? Next) Albums(SqliteConnection db, Guid profile, MusicFilter f)
    {
        var (rows, next) = Page(db, profile, f, $"""
            SELECT al.id, al.library_id, al.parent_id, al.parsed_title, al.parsed_year, al.added_at, m.artist_name,
                {ReplicaRows.Art("poster_url", "al.id")} AS poster_url,
                CASE WHEN k.mode THEN m.clean_song_count ELSE m.song_count END AS song_count,
                CASE WHEN k.mode THEN m.clean_duration_ms ELSE m.duration_ms END AS duration_ms, m.lossless
            {AlbumsFrom(f)} ORDER BY {Order(f, "al", AlbumOrder(f))}
            """, Album);
        var extras = Extras(db, rows.Select(a => a.Id!.Value));
        foreach (var album in rows)
            (album.Overview, album.Genres) = (extras.Overviews.GetValueOrDefault(album.Id!.Value), extras.Genres(album.Id.Value));
        return (rows, next);
    }

    internal static int CountAlbums(SqliteConnection db, Guid profile, MusicFilter f) => Count(db, profile, f, AlbumsFrom(f));

    /// <summary>
    /// With an album and no sort, in disc then track order. "popular" counts the plays of the
    /// profiles the replica holds, not the server's every profile.
    /// </summary>
    internal static (List<MusicSong> Rows, int? Next) Songs(SqliteConnection db, Guid profile, MusicFilter f)
    {
        var track = $"COALESCE(s.disc_number, 1), s.track_number IS NULL, s.track_number, {SortKey("s")}, s.id";
        var released = $"al.parsed_year IS NULL, al.parsed_year, {SortKey("al")}, al.id, {track}";
        var by = f.AlbumsOldestFirst ? released : f.SongSort switch
        {
            MusicSongSort.Title => $"{SortKey("s")}, s.id",
            MusicSongSort.Artist => $"COALESCE(pa.sort_title, pa.parsed_title, ar.sort_title, ar.parsed_title) COLLATE NOCASE, {SortKey("al")}, al.id, {track}",
            MusicSongSort.Album => $"{SortKey("al")}, al.id, {track}",
            MusicSongSort.Released => released,
            MusicSongSort.Added => "s.added_at DESC, s.id DESC",
            MusicSongSort.Popular => $"(SELECT COALESCE(SUM(w.play_count), 0) FROM watch_state w WHERE w.item_id = s.id) DESC, {SortKey("s")}, s.id",
            _ => f.AlbumId is not null ? track : $"{SortKey("s")}, s.id",
        };
        return Page(db, profile, f, $"SELECT {SongColumns} {SongsFrom(f)} ORDER BY {Order(f, "s", by)}", Song);
    }

    internal static int CountSongs(SqliteConnection db, Guid profile, MusicFilter f) => Count(db, profile, f, SongsFrom(f));

    /// <summary>The ids `Songs` lists for f, in no order and without building their rows.</summary>
    internal static List<Guid> SongIds(SqliteConnection db, Guid profile, MusicFilter f) =>
        db.Rows($"SELECT s.id {SongsFrom(f)}", r => ReplicaRows.Id(r, "id")!.Value, f.Args(profile));

    /// <summary>The profile's plays of songs, summed.</summary>
    internal static long Plays(SqliteConnection db, Guid profile, IEnumerable<Guid> songs) =>
        db.Long($"SELECT COALESCE(SUM(play_count), 0) FROM watch_state WHERE account_id = ?1 AND {ReplicaRows.InIds("item_id", "?2")}", profile, ReplicaRows.Json(songs)) ?? 0;

    /// <summary>The genres the profile hears something of in a music library, as listGenres answers each library's.</summary>
    internal static List<Genre> Genres(SqliteConnection db, Guid profile) =>
        db.Rows($"""
            SELECT DISTINCT g.id, g.name, g.tmdb_id FROM genre g JOIN shown_genre ig ON ig.genre_id = g.id
                JOIN item i ON i.id = ig.item_id JOIN library l ON l.id = i.library_id
            WHERE l.kind = 'music' AND i.id {ReplicaRows.BrowsedBy}
            """, r => new Genre { Id = ReplicaRows.Id(r, "id"), Name = r.GetString(r.GetOrdinal("name")), TmdbId = ReplicaRows.Long(r, "tmdb_id") }, profile);

    /// <summary>
    /// listRecentlyPlayedMusic: the server ranks by playback sessions, which the replica lacks, so a
    /// song's last play in watch_state stands in. A song counts for its album and its artists, a
    /// music playlist of the profile's own for itself, and a kid gets albums only, of what it may
    /// hear.
    /// </summary>
    internal static List<MusicRecent> Recent(SqliteConnection db, Guid profile, int limit)
    {
        var kid = db.Text("SELECT kind FROM account WHERE id = ?1", profile) == "kid";
        const string songs = "FROM watch_state w JOIN item s ON s.id = w.item_id";
        const string played = "w.account_id = ?1 AND s.kind = 'song' AND w.last_played_at IS NOT NULL";
        var album = $"""
            SELECT 'album' AS kind, s.parent_id AS id, MAX(w.last_played_at) AS at {songs}
            WHERE {played} AND {ReplicaRows.Browsed("s.parent_id")} GROUP BY s.parent_id
            """;
        var artist = $"""
            SELECT 'artist' AS kind, a AS id, MAX(at) AS at FROM (
                SELECT al.parent_id AS a, w.last_played_at AS at {songs} JOIN item al ON al.id = s.parent_id
                WHERE {played}
                UNION ALL SELECT s.artist_id, w.last_played_at {songs} WHERE {played} AND s.artist_id IS NOT NULL) t
            WHERE {ReplicaRows.Browsed("t.a")} GROUP BY a
            """;
        const string playlist = """
            SELECT 'playlist' AS kind, id, last_played_at AS at FROM playlist
            WHERE account_id = ?1 AND kind = 'music' AND NOT station_owned AND last_played_at IS NOT NULL
            """;
        var union = kid ? album : $"{album} UNION ALL {artist} UNION ALL {playlist}";
        var rows = db.Rows($"SELECT * FROM ({union}) ORDER BY at DESC, id LIMIT ?2",
            r => (Kind: r.GetString(0), Id: ReplicaRows.Id(r, "id")!.Value, At: ReplicaRows.Instant(ReplicaRows.Long(r, "at"))), profile, limit);
        IEnumerable<Guid> Of(string kind) => rows.Where(r => r.Kind == kind).Select(r => r.Id);
        var albums = Albums(db, profile, new() { Only = [.. Of("album")], Limit = MusicFilter.All }).Rows.ToDictionary(a => a.Id!.Value);
        var artists = Artists(db, profile, new() { Only = [.. Of("artist")], Limit = MusicFilter.All }).Rows.ToDictionary(a => a.Id!.Value);
        var playlists = Playlists(db, profile, Of("playlist"));
        return [.. rows.Select(r => r.Kind switch
        {
            "album" => albums.TryGetValue(r.Id, out var a) ? new MusicRecent { Kind = MusicRecentKind.Album, PlayedAt = r.At, Album = a } : null,
            "artist" => artists.TryGetValue(r.Id, out var a) ? new MusicRecent { Kind = MusicRecentKind.Artist, PlayedAt = r.At, Artist = a } : null,
            _ => playlists.TryGetValue(r.Id, out var p) ? new MusicRecent { Kind = MusicRecentKind.Playlist, PlayedAt = r.At, Playlist = p } : null,
        }).OfType<MusicRecent>()];
    }

    /// <summary>A song row: the columns of <see cref="SongColumns"/>.</summary>
    internal static MusicSong Song(SqliteDataReader r)
    {
        var codec = ReplicaRows.Text(r, "codec");
        return new MusicSong
        {
            Id = ReplicaRows.Id(r, "id"),
            LibraryId = ReplicaRows.Id(r, "library_id"),
            AlbumId = ReplicaRows.Id(r, "parent_id"),
            AlbumTitle = ReplicaRows.Text(r, "album_title"),
            AlbumArtistId = ReplicaRows.Id(r, "album_artist_id"),
            ArtistId = ReplicaRows.Id(r, "performer_id"),
            ArtistName = ReplicaRows.Text(r, "artist_name"),
            Title = r.GetString(r.GetOrdinal("parsed_title")),
            DiscNumber = (int?)ReplicaRows.Long(r, "disc_number"),
            TrackNumber = (int?)ReplicaRows.Long(r, "track_number"),
            DurationMs = ReplicaRows.Long(r, "duration_ms"),
            Year = (int?)ReplicaRows.Long(r, "year"),
            Codec = codec,
            Lossless = codec is not null && Lossless(codec),
            Unavailable = ReplicaRows.Long(r, "unavailable") == 1 ? true : null,
            PosterUrl = ReplicaRows.Text(r, "poster_url"),
        };
    }

    /// <summary>The columns <see cref="Song"/> maps from, `s` the song's item and `m` its row of the song table.</summary>
    internal static readonly string SongColumns = $"""
        {ReplicaRows.Art("poster_url", "s.id")} AS poster_url, s.id, s.library_id, s.parent_id, s.parsed_title,
            s.disc_number, s.track_number, m.album_title, m.album_artist_id, m.performer_id, m.artist_name,
            m.duration_ms, m.year, m.codec, m.unavailable
        """;

    /// <summary>mediafile.Lossless.</summary>
    private static bool Lossless(string codec) => codec is "flac" or "alac" or "wavpack" || codec.StartsWith("pcm_", StringComparison.Ordinal);

    /// <summary>An artist row: id, library_id, parsed_title, sort_title, added_at, album_count, song_count, poster_url.</summary>
    internal static MusicArtist Artist(SqliteDataReader r)
    {
        var sortTitle = ReplicaRows.Text(r, "sort_title");
        var title = r.GetString(r.GetOrdinal("parsed_title"));
        return new MusicArtist
        {
            Id = ReplicaRows.Id(r, "id"),
            LibraryId = ReplicaRows.Id(r, "library_id"),
            Name = title,
            SortName = sortTitle ?? title,
            AlbumCount = (int?)ReplicaRows.Long(r, "album_count"),
            SongCount = (int?)ReplicaRows.Long(r, "song_count"),
            AddedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "added_at")),
            PosterUrl = ReplicaRows.Text(r, "poster_url"),
        };
    }

    /// <summary>An album row: id, library_id, parent_id, parsed_title, parsed_year, added_at, artist_name, song_count, duration_ms, lossless, poster_url.</summary>
    internal static MusicAlbum Album(SqliteDataReader r) => new()
    {
        Id = ReplicaRows.Id(r, "id"),
        LibraryId = ReplicaRows.Id(r, "library_id"),
        ArtistId = ReplicaRows.Id(r, "parent_id"),
        ArtistName = ReplicaRows.Text(r, "artist_name"),
        Title = r.GetString(r.GetOrdinal("parsed_title")),
        Year = (int?)ReplicaRows.Long(r, "parsed_year"),
        SongCount = (int?)ReplicaRows.Long(r, "song_count"),
        DurationMs = ReplicaRows.Long(r, "duration_ms"),
        Lossless = ReplicaRows.Long(r, "lossless") == 1,
        AddedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "added_at")),
        PosterUrl = ReplicaRows.Text(r, "poster_url"),
    };

    private static string AlbumOrder(MusicFilter f) => f.AlbumSort switch
    {
        MusicAlbumSort.Artist => $"{SortKey("ar")}, al.parsed_year, {SortKey("al")}, al.id",
        MusicAlbumSort.Year => $"al.parsed_year IS NULL, al.parsed_year DESC, {SortKey("al")}, al.id",
        MusicAlbumSort.Added => "al.added_at DESC, al.id DESC",
        _ => $"{SortKey("al")}, al.id",
    };

    private static string ArtistsFrom(MusicFilter f) => $"""
        FROM item a JOIN {ArtistTable} m ON m.item_id = a.id JOIN profile_audience k ON k.account_id = ?1
        WHERE a.kind = 'artist' AND {Common("a", "a", f)}
        """;

    private static string AlbumsFrom(MusicFilter f) => $"""
        FROM item al JOIN {AlbumTable} m ON m.item_id = al.id JOIN item ar ON ar.id = al.parent_id
            JOIN profile_audience k ON k.account_id = ?1
        WHERE al.kind = 'album' AND (?2 IS NULL OR al.parent_id = ?2) AND {Common("al", "al", f)}
        """;

    private static string SongsFrom(MusicFilter f) => $"""
        FROM item s JOIN {SongTable} m ON m.item_id = s.id JOIN item al ON al.id = s.parent_id
            JOIN item ar ON ar.id = al.parent_id LEFT JOIN item pa ON pa.id = s.artist_id
        WHERE s.kind = 'song' AND (?2 IS NULL OR al.parent_id = ?2 OR s.artist_id = ?2)
            AND (?3 IS NULL OR s.parent_id = ?3) AND {Common("s", "al", f)}
        """;

    /// <summary>The server's common over `alias`: genre on it or on `album`; query; id; favorites; and what the profile hears.</summary>
    private static string Common(string alias, string album, MusicFilter f) => $"""
        {ReplicaRows.Browsed($"{alias}.id")}
            AND {ReplicaSearch.Candidates("fts_item", "item_id", $"{alias}.id", f.Query ?? "", "?10")}
                (?10 IS NULL OR instr(lower({alias}.parsed_title), lower(?10)) > 0)
            AND (?4 IS NULL OR EXISTS (SELECT 1 FROM shown_genre ig
                WHERE ig.item_id IN ({alias}.id, {album}.id) AND ig.genre_id = ?4))
            AND (?8 IS NULL OR {alias}.id = ?8)
            AND (NOT ?5 OR {alias}.id IN (SELECT item_id FROM favorite WHERE account_id = ?1))
            AND (?9 IS NULL OR {ReplicaRows.InIds($"{alias}.id", "?9")})
            AND {EveryArg}
        """;

    /// <summary>
    /// A condition true of any arguments that names each of ?1 to ?9, as a statement that leaves one
    /// out below its highest leaves that one unbound.
    /// </summary>
    private const string EveryArg = "?2 IS ?2 AND ?3 IS ?3 AND ?6 IS ?6 AND ?7 IS ?7";

    private static string SortKey(string alias) => $"COALESCE({alias}.sort_title, {alias}.parsed_title) COLLATE NOCASE";

    private static string Order(MusicFilter f, string alias, string by)
    {
        var order = f.Reversed ? OrderBy.Reversed(by) : by;
        return f.Query is not null && f.AlbumSort is null && f.SongSort is null ? $"instr(lower({alias}.parsed_title), lower(?10)) != 1, {order}" : order;
    }

    /// <summary>One page, and where the next starts when there is more.</summary>
    private static (List<T> Rows, int? Next) Page<T>(SqliteConnection db, Guid profile, MusicFilter f, string sql, Func<SqliteDataReader, T> read)
    {
        var rows = db.Rows($"{sql} LIMIT ?6 OFFSET ?7", read, f.Args(profile));
        return rows.Count > f.Limit ? (rows.GetRange(0, f.Limit), f.Offset + f.Limit) : (rows, null);
    }

    private static int Count(SqliteConnection db, Guid profile, MusicFilter f, string from) =>
        (int)(db.Long($"SELECT COUNT(*) {from}", f.Args(profile)) ?? 0);

    /// <summary>The overviews and genres the server adds to artists and albums, by item.</summary>
    internal static (Dictionary<Guid, string> Overviews, Func<Guid, List<Genre>> Genres) Extras(SqliteConnection db, IEnumerable<Guid> ids)
    {
        var json = ReplicaRows.Json(ids);
        var overviews = db.Rows($"SELECT item_id, overview FROM shown_metadata WHERE {ReplicaRows.InIds("item_id", "?1")}",
            r => (Id: ReplicaRows.Id(r, "item_id")!.Value, Overview: ReplicaRows.Text(r, "overview")), json)
            .Where(o => o.Overview is not null).ToDictionary(o => o.Id, o => o.Overview!);
        var genres = db.Rows($"""
            SELECT ig.item_id, g.id, g.name, g.tmdb_id FROM genre g JOIN shown_genre ig ON ig.genre_id = g.id
            WHERE {ReplicaRows.InIds("ig.item_id", "?1")} ORDER BY g.name
            """, r => (Item: ReplicaRows.Id(r, "item_id")!.Value, Genre: new Genre { Id = ReplicaRows.Id(r, "id"), Name = r.GetString(2), TmdbId = ReplicaRows.Long(r, "tmdb_id") }), json)
            .ToLookup(g => g.Item, g => g.Genre);
        return (overviews, id => [.. genres[id]]);
    }

    /// <summary>The music playlists of ids the profile has played, each with the songs it may hear, its art and its cover.</summary>
    private static Dictionary<Guid, Playlist> Playlists(SqliteConnection db, Guid profile, IEnumerable<Guid> ids) =>
        db.Rows($"""
            SELECT p.id, p.name,
                (SELECT COUNT(*) FROM playlist_row r WHERE r.playlist_id = p.id AND {ReplicaRows.Browsed("r.item_id")}) AS item_count,
                (SELECT {ReplicaRows.Art("poster_url", "r.item_id")} FROM playlist_row r
                    WHERE r.playlist_id = p.id AND {ReplicaRows.Browsed("r.item_id")} ORDER BY r.seq LIMIT 1) AS poster_url,
                (SELECT c.id FROM cover c WHERE c.playlist_id = p.id AND (c.item_id IS NULL
                    OR EXISTS (SELECT 1 FROM playlist_entry ce WHERE ce.playlist_id = p.id AND ce.item_id = c.item_id)
                        AND {ReplicaRows.Browsed("c.item_id")})) AS cover_id
            FROM playlist p WHERE {ReplicaRows.InIds("p.id", "?2")}
            """, r =>
        {
            var id = ReplicaRows.Id(r, "id")!.Value;
            return new Playlist
            {
                Id = id,
                Name = r.GetString(r.GetOrdinal("name")),
                Kind = PlaylistKind.Music,
                ItemCount = (int?)ReplicaRows.Long(r, "item_count"),
                PosterUrl = ReplicaRows.Text(r, "poster_url"),
                ImageUrl = ReplicaRows.Id(r, "cover_id") is { } cover ? $"/api/v2/profiles/{profile}/playlists/{id}/image?v={cover}" : null,
            };
        }, profile, ReplicaRows.Json(ids)).ToDictionary(p => p.Id!.Value);
}
