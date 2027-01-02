using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Sync;

/// <summary>
/// The catalog's reads over the replica for a profile bound at ?1: an item as getItem answers it,
/// its children, editions and credits, stars, and the progress through shows that tiles and details
/// count from episodes' watch states.
/// </summary>
internal static class CatalogRows
{
    /// <summary>
    /// Seasons by number with specials (0 or none) last, then episodes by number, over an episode
    /// `item` and its season `se`, as item.episodes orders a show's episodes.
    /// </summary>
    internal const string EpisodeOrder = "COALESCE(se.season_number, 0) = 0, se.season_number, se.id, item.episode_number, item.id";

    /// <summary>A movie, show, season or episode the profile may open, as getItem answers it with its editions; null for none.</summary>
    internal static Item? Item(SqliteConnection db, Guid profile, Guid id)
    {
        if (ReplicaRows.ItemsByIds(db, profile, [id]).FirstOrDefault() is not { } item) return null;
        if (item.Kind is ItemKind.Movie or ItemKind.Episode) item.Editions = Editions(db, id);
        return item;
    }

    /// <summary>
    /// A show's seasons or a season's episodes the profile may open, by number with specials (season
    /// 0) last, then by title.
    /// </summary>
    internal static List<Item> Children(SqliteConnection db, Guid profile, Guid parent) =>
        ReplicaRows.Items(db, profile,
            $"i.parent_id = ?2 AND {ReplicaRows.Seen("i.id")} ORDER BY i.season_number IS 0, COALESCE(i.season_number, 0), i.episode_number, COALESCE(m.title, i.parsed_title), i.id",
            parent);

    /// <summary>
    /// The profile's progress through each show of shows, or every show, over the seasons and
    /// episodes it may open: what getShowProgress answers for it, counted as the replica clients
    /// count a show's tile and details. The seasons leave out specials, every episode counts, and the
    /// next episode is the one Play starts. With runs, the show's and each season's Play button is read
    /// from the run the replica holds, as PlayButton says.
    /// </summary>
    internal static List<ShowProgress> ShowProgress(SqliteConnection db, Guid profile, IReadOnlyCollection<Guid>? shows = null, bool runs = false)
    {
        // A few shows look each row up in the view; every show reads the view once.
        string Scoped(string show) => shows is null ? "1" : ReplicaRows.InIds(show, "?2");
        string Open(string id) => shows is null ? $"{id} {ReplicaRows.SeenBy}" : ReplicaRows.Seen(id);
        object?[] args = shows is null ? [profile] : [profile, ReplicaRows.Json(shows)];
        var seasons = db.Rows($"""
            SELECT se.parent_id, se.id, se.season_number FROM item se
            WHERE +se.kind = 'season' AND {Scoped("se.parent_id")} AND {Open("se.id")}
            ORDER BY COALESCE(se.season_number, 0) = 0, se.season_number, se.id
            """, r => (Show: ReplicaRows.Id(r, "parent_id")!.Value, Season: ReplicaRows.Id(r, "id")!.Value, Number: ReplicaRows.Long(r, "season_number")), args);
        var episodes = db.Rows($"""
            SELECT se.parent_id AS show_id, se.id AS season_id, se.season_number, item.id, COALESCE(w.watched, 0) AS watched,
                COALESCE(w.position_ms, 0) > 0 AS going, w.last_played_at, {ReplicaRows.Unavailable("item.id")} AS gone
            FROM item JOIN item se ON se.id = item.parent_id
                LEFT JOIN watch_state w ON w.account_id = ?1 AND w.item_id = item.id
            WHERE +item.kind = 'episode' AND +se.kind = 'season' AND {Scoped("se.parent_id")} AND {Open("item.id")}
            ORDER BY se.parent_id, {EpisodeOrder}
            """, r => new Episode(ReplicaRows.Id(r, "show_id")!.Value, ReplicaRows.Id(r, "season_id")!.Value, ReplicaRows.Id(r, "id")!.Value,
                ReplicaRows.Long(r, "watched") == 1, ReplicaRows.Long(r, "going") == 1, ReplicaRows.Instant(ReplicaRows.Long(r, "last_played_at")),
                ReplicaRows.Long(r, "season_number"), ReplicaRows.Long(r, "gone") == 1), args);
        var held = runs ? RunsOf(db, profile) : [];
        var ids = shows ?? db.Rows($"SELECT i.id FROM item i WHERE +i.kind = 'show' AND i.id {ReplicaRows.SeenBy}", r => ReplicaRows.Id(r, "id")!.Value, profile);
        var open = shows is null ? ids.ToHashSet() : db.Rows(
            $"SELECT i.id FROM item i WHERE +i.kind = 'show' AND {ReplicaRows.InIds("i.id", "?2")} AND {ReplicaRows.Seen("i.id")}",
            r => ReplicaRows.Id(r, "id")!.Value, args).ToHashSet();
        var seasonsOf = seasons.ToLookup(s => s.Show);
        var episodesOf = episodes.ToLookup(e => e.Show);
        return [.. ids.Where(open.Contains).Select(show =>
        {
            var all = episodesOf[show].ToList();
            var bySeason = all.ToLookup(e => e.Season);
            var progress = Count(all);
            var current = runs && held.TryGetValue(show, out var run) ? CurrentOf(all, run) : null;
            return new ShowProgress
            {
                ShowId = show,
                Seasons = seasonsOf[show].Count(s => s.Number != 0),
                Episodes = progress.Episodes,
                Unwatched = progress.Unwatched,
                InProgress = progress.InProgress,
                WatchStep = progress.WatchStep,
                LastPlayedAt = all.Max(e => e.LastPlayed),
#pragma warning disable CS0618
                NextEpisodeId = Target(all)?.Id,
#pragma warning restore CS0618
                PlayButton = runs ? Button(RunOrder(all).Where(e => !e.Gone).ToList(), current) : null,
                SeasonProgress = [.. seasonsOf[show].Select(s =>
                {
                    var season = Count(bySeason[s.Season].ToList());
                    return new SeasonProgress
                    {
                        SeasonId = s.Season, Episodes = season.Episodes, Unwatched = season.Unwatched, InProgress = season.InProgress, WatchStep = season.WatchStep,
                        PlayButton = runs ? Button(bySeason[s.Season].Where(e => !e.Gone).ToList(), current) : null,
                    };
                })],
            };
        })];
    }

    /// <summary>
    /// The item's editions that have files, as getItem answers them: default first then by name, each
    /// with its copies, the tallest picture first.
    /// </summary>
    internal static List<Edition> Editions(SqliteConnection db, Guid item) =>
        [.. Cuts(db, item).Where(c => c.Files > 0).Select((c, index) => (Cut: c, Index: index))
            .OrderBy(c => !c.Cut.IsDefault).ThenBy(c => c.Cut.Name.ToLowerInvariant(), StringComparer.Ordinal).ThenBy(c => c.Index)
            .Select(c => new Edition { Id = c.Cut.Id, Name = c.Cut.Name, IsDefault = c.Cut.IsDefault, RuntimeMs = c.Cut.RuntimeMs, Copies = Copies(db, c.Cut.Id) })];

    /// <summary>The name a row shows for one of the item's editions, as the server's editionName: null while it has fewer than two with files.</summary>
    internal static string? EditionName(SqliteConnection db, Guid item, Guid edition)
    {
        var cuts = Cuts(db, item);
        return cuts.Count(c => c.Files > 0) > 1 ? cuts.FirstOrDefault(c => c.Id == edition)?.Name : null;
    }

    /// <summary>The credits of an item the profile may open, as getItemCredits answers them; null for one it may not.</summary>
    internal static ItemCredits? Credits(SqliteConnection db, Guid profile, Guid item)
    {
        if (db.Long($"SELECT 1 FROM item i WHERE i.id = ?2 AND {ReplicaRows.Seen("i.id")}", profile, item) is null) return null;
        var credits = new ItemCredits { Cast = [], Crew = [] };
        foreach (var (kind, credit) in db.Rows($"""
            SELECT c.person_id, p.name, p.profile_path, p.headshot_url, c.kind, c.character, c.job, c.department
            FROM {ReplicaShown.ShownCredits} c JOIN person p ON p.id = c.person_id
            WHERE c.item_id = ?1 ORDER BY c.kind, c.position
            """, r => (ReplicaRows.Text(r, "kind"), new Credit
        {
            PersonId = ReplicaRows.Id(r, "person_id"),
            Name = r.GetString(r.GetOrdinal("name")),
            ProfilePath = ReplicaRows.Text(r, "profile_path"),
            HeadshotUrl = ReplicaRows.Text(r, "headshot_url"),
            Character = ReplicaRows.Text(r, "character"),
            Job = ReplicaRows.Text(r, "job"),
            Department = ReplicaRows.Text(r, "department"),
        }), item))
            (kind == "cast" ? credits.Cast : credits.Crew).Add(credit);
        return credits;
    }

    /// <summary>
    /// Whether the profile starred the title, collection or playlist: a title only while it may open
    /// it.
    /// </summary>
    internal static bool IsFavorite(SqliteConnection db, Guid profile, Guid id) =>
        db.Long($"""
            SELECT EXISTS (SELECT 1 FROM favorite f WHERE f.account_id = ?1 AND f.item_id = ?2 AND {ReplicaRows.Seen("f.item_id")})
                OR EXISTS (SELECT 1 FROM favorite_playlist f WHERE f.account_id = ?1 AND f.playlist_id = ?2)
                OR EXISTS (SELECT 1 FROM favorite_collection f WHERE f.account_id = ?1 AND f.collection_id = ?2)
            """, profile, id) == 1;

    /// <summary>Every title, collection and playlist the profile starred, a title only while it may open it.</summary>
    internal static HashSet<Guid> Favorites(SqliteConnection db, Guid profile) =>
        db.Rows($"""
            SELECT f.item_id AS id FROM favorite f WHERE f.account_id = ?1 AND f.item_id {ReplicaRows.SeenBy}
            UNION SELECT playlist_id FROM favorite_playlist WHERE account_id = ?1
            UNION SELECT collection_id FROM favorite_collection WHERE account_id = ?1
            """, r => ReplicaRows.Id(r, "id")!.Value, profile).ToHashSet();

    /// <summary>
    /// What the profile starred, most recently first, with its kind: a title only while it may open
    /// it, and none of a kind this build does not know.
    /// </summary>
    internal static List<(Guid Id, FavoriteKind Kind)> Starred(SqliteConnection db, Guid profile) =>
        db.Rows($"""
            SELECT f.item_id AS id, i.kind, f.created_at FROM favorite f JOIN item i ON i.id = f.item_id WHERE f.account_id = ?1 AND {ReplicaRows.Seen("f.item_id")}
            UNION ALL SELECT playlist_id, 'playlist', created_at FROM favorite_playlist WHERE account_id = ?1
            UNION ALL SELECT collection_id, 'collection', created_at FROM favorite_collection WHERE account_id = ?1
            ORDER BY created_at DESC, id
            """, r => (Id: ReplicaRows.Id(r, "id"), Kind: ReplicaRows.Known<FavoriteKind>(ReplicaRows.Text(r, "kind"))), profile)
            .Where(s => s.Id is not null && s.Kind is not null).Select(s => (s.Id!.Value, s.Kind!.Value)).ToList();

    /// <summary>
    /// Every movie or show of kind the profile browses, and apart the kids' titles it may open but
    /// browses only under the Kids pick, as Hide kids' content holds them apart.
    /// </summary>
    internal static (List<Item> Browsed, List<Item> Apart) Titles(SqliteConnection db, Guid profile, ItemKind kind)
    {
        var text = kind == ItemKind.Show ? "show" : "movie";
        return (ReplicaRows.Items(db, profile, $"i.kind = ?2 AND i.id {ReplicaRows.BrowsedBy}", text),
            ReplicaRows.Items(db, profile,
                $"i.kind = ?2 AND i.id IN (SELECT item_id FROM kids_item) AND NOT i.id {ReplicaRows.BrowsedBy} AND i.id {ReplicaRows.SeenBy}", text));
    }

    /// <summary>
    /// A person the profile meets, as the server's person.seen: anyone while it browses everything
    /// and TMDB's credits show (a person of the server's own, whoever shows), else one a shown credit
    /// ties to a title it browses; null for another.
    /// </summary>
    internal static Person? Person(SqliteConnection db, Guid profile, Guid id) =>
        db.Rows($"{People} AND p.id = ?2", ReplicaRows.Person, profile, id).FirstOrDefault();

    /// <summary>
    /// The movies, shows and episodes the profile browses and the people it meets that query finds,
    /// as the server's search finds them: of each kind the first limit, a title starting with it
    /// first, then by title; people likewise by name.
    /// </summary>
    internal static (List<Item> Items, List<Person> People) Search(SqliteConnection db, Guid profile, string query, int limit)
    {
        var ids = db.Rows($"""
            SELECT id FROM (
                SELECT i.id, ROW_NUMBER() OVER (PARTITION BY i.kind ORDER BY
                    NOT (instr(lower(i.parsed_title), lower(?2)) = 1 OR instr(lower(COALESCE(s.title, '')), lower(?2)) = 1), {ReplicaRows.TitleOrder}) AS n
                FROM item i LEFT JOIN shown_metadata s ON s.item_id = i.id
                WHERE {ReplicaSearch.Item(query, "?2")} AND i.id {ReplicaRows.BrowsedBy})
            WHERE n <= ?3 ORDER BY n
            """, r => ReplicaRows.Id(r, "id")!.Value, profile, query, limit);
        var found = ReplicaRows.Items(db, profile, ReplicaRows.InIds("i.id", "?2"), ReplicaRows.Json(ids)).ToDictionary(i => i.Id!.Value);
        var people = db.Rows($"""
            {People} AND {ReplicaSearch.Person(query, "?2")}
            ORDER BY instr(lower(p.name), lower(?2)) != 1, p.name COLLATE NOCASE, p.id LIMIT ?3
            """, ReplicaRows.Person, profile, query, limit);
        return ([.. ids.Where(found.ContainsKey).Select(id => found[id])], people);
    }

    /// <summary>Every person the profile bound at ?1 meets, over `person p`, for a condition to follow with its AND (see <see cref="Person"/>).</summary>
    private static readonly string People = $"""
        SELECT p.id, p.name, p.tmdb_id, p.profile_path, p.headshot_url FROM person p JOIN profile_audience a ON a.account_id = ?1
        WHERE ((a.browse_mode = 0 AND (p.tmdb_id IS NULL OR {ReplicaShown.UsesRemote}))
            OR EXISTS (SELECT 1 FROM {ReplicaShown.ShownCredits} c JOIN profile_item v ON v.item_id = c.item_id AND v.account_id = a.account_id
                WHERE c.person_id = p.id))
        """;

    /// <summary>The titles the profile browses that a shown credit names the person in, each once, by title.</summary>
    internal static List<Item> Credited(SqliteConnection db, Guid profile, Guid person) =>
        ReplicaRows.Items(db, profile,
            $"i.id IN (SELECT c.item_id FROM {ReplicaShown.ShownCredits} c WHERE c.person_id = ?2) AND i.id {ReplicaRows.BrowsedBy} ORDER BY {ReplicaRows.TitleOrder}",
            person);

    /// <summary>
    /// The movie collections the profile browses, by name, as listCollections answers them, or the one
    /// of only: those holding two or more while TMDB's metadata shows, less one holding nothing the
    /// profile browses for a kid or an adult hiding kids' content. Each counts the movies the profile browses.
    /// </summary>
    internal static List<Collection> Collections(SqliteConnection db, Guid profile, Guid? only = null)
    {
        var browsed = "(SELECT COUNT(*) FROM collection_movie cm WHERE cm.collection_id = c.id AND cm.item_id IN (SELECT item_id FROM profile_item WHERE account_id = ?1))";
        return db.Rows($"""
            SELECT c.*, {browsed} AS movie_count, {CollectionShown}
            FROM collection c, (SELECT browse_mode AS mode FROM profile_audience WHERE account_id = ?1) a
            WHERE {ReplicaShown.UsesRemote} AND (SELECT COUNT(*) FROM collection_movie n WHERE n.collection_id = c.id) >= 2
                AND (a.mode = 0 OR {browsed} > 0) AND (?2 IS NULL OR c.id = ?2)
            ORDER BY c.name COLLATE NOCASE, c.id
            """, ReadCollection, profile, only);
    }

    /// <summary>
    /// The collections by id, whoever may see them, with the art and progress the profile is shown,
    /// for a playlist entry to fill in: its MovieCount is the entry's, so the entry sets it and the step.
    /// </summary>
    internal static Dictionary<Guid, Collection> CollectionsByIds(SqliteConnection db, Guid profile, IEnumerable<Guid> ids) =>
        db.Rows($"SELECT c.*, 0 AS movie_count, {CollectionShown} FROM collection c WHERE {ReplicaRows.InIds("c.id", "?2")}",
            ReadCollection, profile, ReplicaRows.Json(ids.Distinct())).ToDictionary(c => c.Id!.Value);

    /// <summary>unwatched_count and in_progress of collection `c` over the movies the profile at ?1 browses, and the art it is shown.</summary>
    private static readonly string CollectionShown = $"""
        (SELECT COUNT(*) FROM collection_movie cm WHERE cm.collection_id = c.id AND {ReplicaRows.Browsed("cm.item_id")}
            AND NOT EXISTS (SELECT 1 FROM watch_state w WHERE w.account_id = ?1 AND w.item_id = cm.item_id AND w.watched)) AS unwatched_count,
        EXISTS (SELECT 1 FROM collection_movie cm JOIN watch_state w ON w.item_id = cm.item_id AND w.account_id = ?1
            WHERE cm.collection_id = c.id AND {ReplicaRows.Browsed("cm.item_id")} AND w.position_ms > 0) AS in_progress,
        (SELECT poster_url FROM profile_collection_art WHERE account_id = ?1 AND collection_id = c.id) AS poster_url,
        (SELECT backdrop_url FROM profile_collection_art WHERE account_id = ?1 AND collection_id = c.id) AS backdrop_url
        """;

    private static Collection ReadCollection(SqliteDataReader r)
    {
        var (count, unwatched, going) = ((int)(ReplicaRows.Long(r, "movie_count") ?? 0), (int)(ReplicaRows.Long(r, "unwatched_count") ?? 0), ReplicaRows.Long(r, "in_progress") == 1);
        return new Collection
        {
            Id = ReplicaRows.Id(r, "id"),
            Name = r.GetString(r.GetOrdinal("name")),
            Overview = ReplicaRows.Text(r, "overview"),
            TmdbId = ReplicaRows.Long(r, "tmdb_id"),
            MovieCount = count,
            UnwatchedCount = unwatched,
            InProgress = going,
            WatchStep = WatchSteps.Container(count, count - unwatched, going),
            PosterUrl = ReplicaRows.Text(r, "poster_url"),
            BackdropUrl = ReplicaRows.Text(r, "backdrop_url"),
            CreatedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "created_at")),
            ModifiedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "modified_at")),
        };
    }

    /// <summary>The collection's movies the profile browses, as listCollectionMovies answers them: by release date (a bare year before full dates of that year, undated last), then sort title.</summary>
    internal static List<Item> CollectionMovies(SqliteConnection db, Guid profile, Guid collection)
    {
        const string released = "COALESCE((SELECT md.release_date FROM shown_metadata md WHERE md.item_id = i.id), CAST(i.parsed_year AS TEXT))";
        return ReplicaRows.Items(db, profile, $"""
            i.id IN (SELECT cm.item_id FROM collection_movie cm WHERE cm.collection_id = ?2) AND {ReplicaRows.Browsed("i.id")}
            ORDER BY {released} IS NULL, {released}, {ReplicaRows.SortTitle("i")} COLLATE NOCASE, i.id
            """, collection);
    }

    /// <summary>
    /// The profile's place in the collection from the replica's anchor, whose play order is movies:
    /// the anchor's seq while that row still holds its movie, else the movie's row, else the rows
    /// from its seq on; resuming while that movie has a position. Null with no anchor.
    /// </summary>
    internal static CollectionProgress? CollectionPlace(SqliteConnection db, Guid profile, Guid collection, IReadOnlyList<Guid> movies)
    {
        var anchor = db.Rows("SELECT seq, item_id FROM collection_progress WHERE account_id = ?1 AND collection_id = ?2",
            r => (Seq: (int)r.GetInt64(0), Item: ReplicaRows.Id(r, "item_id")), profile, collection);
        if (anchor.Count == 0) return null;
        var (seq, item) = anchor[0];
        var index = item is { } it && seq < movies.Count && movies[seq] == it ? seq
            : item is { } moved && movies.ToList().IndexOf(moved) is >= 0 and var found ? found
            : Math.Min(seq, movies.Count);
        if (index >= movies.Count)
            return new CollectionProgress { CollectionId = collection, Status = ContainerProgressStatus.Complete, Index = movies.Count, Count = movies.Count };
        var position = db.Long("SELECT position_ms FROM watch_state WHERE account_id = ?1 AND item_id = ?2", profile, movies[index]) ?? 0;
        return new CollectionProgress
        {
            CollectionId = collection,
            Status = position > 0 ? ContainerProgressStatus.Resuming : ContainerProgressStatus.Next,
            Index = index,
            Count = movies.Count,
            ItemId = movies[index],
        };
    }

    /// <summary>A page of the occasion's titles the profile browses, by title, as listItems pages them.</summary>
    internal static List<Item> OccasionMembers(SqliteConnection db, Guid profile, Guid occasion, int limit, int offset) =>
        ReplicaRows.Items(db, profile,
            $"i.id IN (SELECT item_id FROM occasion_member WHERE occasion_id = ?2) AND {ReplicaRows.Browsed("i.id")} ORDER BY {ReplicaRows.TitleOrder} LIMIT ?3 OFFSET ?4",
            occasion, limit, offset);

    private sealed record Episode(Guid Show, Guid Season, Guid Id, bool Watched, bool Going, DateTimeOffset? LastPlayed, long? SeasonNumber, bool Gone);

    /// <summary>The profile's show_progress rows, each show's item and seq.</summary>
    private static Dictionary<Guid, (Guid? Item, long Seq)> RunsOf(SqliteConnection db, Guid profile) =>
        db.Rows("SELECT show_id, item_id, seq FROM show_progress WHERE account_id = ?1",
            r => (Show: ReplicaRows.Id(r, "show_id")!.Value, Item: ReplicaRows.Id(r, "item_id"), Seq: ReplicaRows.Long(r, "seq") ?? 0), profile)
            .ToDictionary(x => x.Show, x => (x.Item, x.Seq));

    /// <summary>A show's episodes in its run's play order: the specials (season 0 or none) only when nothing else is there.</summary>
    private static List<Episode> RunOrder(List<Episode> all) =>
        all.Any(e => e.SeasonNumber is not (null or 0)) ? [.. all.Where(e => e.SeasonNumber is not (null or 0))] : all;

    /// <summary>
    /// The episode a run is at: the first with a file on disk from the index of its item in the play
    /// order, else from its seq; null with no run or none after. A complete run sits past the last.
    /// </summary>
    private static Guid? CurrentOf(List<Episode> all, (Guid? Item, long Seq) run)
    {
        var order = RunOrder(all);
        var at = run.Item is { } item && order.FindIndex(e => e.Id == item) is >= 0 and var found ? found : run.Seq;
        return order.Skip((int)Math.Min(at, order.Count)).FirstOrDefault(e => !e.Gone)?.Id;
    }

    /// <summary>
    /// PlayButton over a pool of episodes with a file on disk, in play order: Continue at the run's
    /// episode when it is in the pool, else Start or Rewatch at the first, or Continue at the first
    /// unwatched once some but not all are watched; null for an empty pool.
    /// </summary>
    private static PlayButton? Button(List<Episode> pool, Guid? current)
    {
        if (pool.Count == 0) return null;
        if (current is { } run && pool.Any(e => e.Id == run)) return new PlayButton { State = PlayButtonState.Active_run, EpisodeId = run };
        var watched = pool.Count(e => e.Watched);
        return watched == 0 ? new PlayButton { State = PlayButtonState.None_watched, EpisodeId = pool[0].Id }
            : watched < pool.Count ? new PlayButton { State = PlayButtonState.Partly_watched, EpisodeId = pool.First(e => !e.Watched).Id }
            : new PlayButton { State = PlayButtonState.All_watched, EpisodeId = pool[0].Id };
    }

    private static (int Episodes, int Unwatched, bool InProgress, int WatchStep) Count(List<Episode> episodes)
    {
        var watched = episodes.Count(e => e.Watched);
        var going = episodes.Any(e => e.Going);
        return (episodes.Count, episodes.Count - watched, going, WatchSteps.Container(episodes.Count, watched, going));
    }

    /// <summary>
    /// The episode Play starts, of a show's or season's in play order: the one in progress played
    /// last, else the one after the last watched, else the first unwatched, else the first. An
    /// episode carries no season number of its own, so the references' rule of specials only when
    /// nothing else is left keeps every episode.
    /// </summary>
    private static Episode? Target(List<Episode> episodes)
    {
        if (Latest(episodes.Where(e => e.Going)) is { } going) return going;
        if (Latest(episodes.Where(e => e.Watched)) is { } watched && episodes.IndexOf(watched) + 1 < episodes.Count)
            return episodes[episodes.IndexOf(watched) + 1];
        return episodes.FirstOrDefault(e => !e.Watched) ?? episodes.FirstOrDefault();
    }

    /// <summary>The one played last; of several never played, the first.</summary>
    private static Episode? Latest(IEnumerable<Episode> episodes) =>
        episodes.Aggregate((Episode?)null, (best, e) => best is null || (e.LastPlayed ?? DateTimeOffset.MinValue) > (best.LastPlayed ?? DateTimeOffset.MinValue) ? e : best);

    /// <summary>One of edition.Repo's editions of an item, with or without files.</summary>
    private sealed record Cut(Guid Id, string Tag, long? RuntimeMs, long Files, long OnDisk)
    {
        public string Name { get; set; } = "";

        public bool IsDefault { get; set; }
    }

    /// <summary>
    /// Every edition of an item in id order, each runtime falling back to its largest file's, named
    /// and the default picked as edition.all does: an untagged cut is "Standard", or "N-minute cut"
    /// while the title has several with files; the default is the first untagged one with a file on
    /// disk, else the first with one, else the same among those with files.
    /// </summary>
    private static List<Cut> Cuts(SqliteConnection db, Guid item)
    {
        var cuts = db.Rows($"""
            SELECT e.id, COALESCE(e.tag, '') AS tag, {ReplicaRows.Runtime("e.id")} AS runtime_ms,
                (SELECT COUNT(*) FROM edition_file ef WHERE ef.edition_id = e.id) AS files,
                (SELECT COUNT(*) FROM edition_file ef JOIN media_file f ON f.id = ef.media_file_id
                    WHERE ef.edition_id = e.id AND f.missing_at IS NULL) AS on_disk
            FROM edition e WHERE e.item_id = ?1 ORDER BY e.id
            """, r => new Cut(ReplicaRows.Id(r, "id")!.Value, r.GetString(1), ReplicaRows.Long(r, "runtime_ms"), r.GetInt64(3), r.GetInt64(4)), item);
        var untagged = cuts.Count(c => c.Tag.Length == 0 && c.Files > 0);
        Cut? chosen = null;
        foreach (var needOnDisk in new[] { true, false })
        {
            if (chosen is not null) break;
            foreach (var cut in cuts)
                if (cut.Files > 0 && (!needOnDisk || cut.OnDisk > 0) && (chosen is null || chosen.Tag.Length > 0 && cut.Tag.Length == 0))
                    chosen = cut;
        }
        foreach (var cut in cuts)
        {
            cut.IsDefault = ReferenceEquals(cut, chosen);
            cut.Name = cut.Tag.Length > 0 ? cut.Tag : untagged > 1 && cut.RuntimeMs is { } runtime ? $"{(runtime + 30_000) / 60_000}-minute cut" : "Standard";
        }
        return cuts;
    }

    private static List<EditionCopy> Copies(SqliteConnection db, Guid edition) =>
        db.Rows("""
            SELECT f.id, t.width, t.height, t.hdr_format, f.missing_at IS NOT NULL AS missing FROM edition_file ef
                JOIN media_file f ON f.id = ef.media_file_id
                LEFT JOIN track t ON t.id = (SELECT v.id FROM track v WHERE v.media_file_id = f.id AND v.kind = 'video' ORDER BY v.stream_index LIMIT 1)
            WHERE ef.edition_id = ?1
            ORDER BY COALESCE(t.height, 0) DESC, COALESCE(t.width, 0) DESC, f.size_bytes DESC, f.id
            """, r =>
        {
            var (width, height) = ((int?)ReplicaRows.Long(r, "width"), (int?)ReplicaRows.Long(r, "height"));
            return new EditionCopy
            {
                MediaFileId = ReplicaRows.Id(r, "id"),
                Quality = Quality(width ?? 0, height ?? 0),
                Width = width,
                Height = height,
                HdrFormat = ReplicaRows.Known<HdrFormat>(ReplicaRows.Text(r, "hdr_format")),
                Unavailable = ReplicaRows.Long(r, "missing") == 1 ? true : null,
            };
        }, edition);

    /// <summary>edition.Copy.Quality: null for a file without video.</summary>
    private static string? Quality(int width, int height) => (width, height) switch
    {
        _ when width >= 3200 || height >= 2000 => "4K",
        _ when width >= 1600 || height >= 1000 => "1080p",
        _ when width >= 1200 || height >= 700 => "720p",
        _ when width > 0 || height > 0 => "SD",
        _ => null,
    };
}
