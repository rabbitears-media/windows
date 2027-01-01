using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>The catalog's lists read from the replica: library titles, marks, people, collections, occasions and search.</summary>
public class CatalogListsTests
{
    /// <summary>A movie like the started one, in its library, with what differs.</summary>
    private static Guid Movie(Microsoft.Data.Sqlite.SqliteConnection db, string title, string? audience = null, int? year = null)
    {
        var id = Guid.CreateVersion7();
        db.Execute("""
            INSERT INTO item (id, library_id, kind, parsed_title, parsed_year, added_at, audience, shown_audience)
            SELECT ?1, library_id, 'movie', ?3, ?4, added_at, ?5, COALESCE(?5, 'adults') FROM item WHERE id = ?2
            """, id, Started, title, year, audience);
        return id;
    }

    private static List<Guid> Ids(IEnumerable<Item> items) => [.. items.Select(i => i.Id!.Value)];

    [Fact]
    public async Task HideKidsContentHoldsKidsTitlesApart()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var bunny = Guid.Empty;
        await Seed(replica, db => bunny = Movie(db, "Bunny", "kids"));

        var (browsed, apart) = await replica.ReadAsync(db => CatalogRows.Titles(db, Admin, ItemKind.Movie));
        Assert.Equal([Started, bunny], Ids(browsed).Order());
        Assert.Empty(apart);

        await Seed(replica, db => db.Execute($"UPDATE {ReplicaPeople.Stored("account")} SET hide_kids_content = 1 WHERE id = ?1", Admin));
        (browsed, apart) = await replica.ReadAsync(db => CatalogRows.Titles(db, Admin, ItemKind.Movie));
        Assert.Equal([Started], Ids(browsed));
        Assert.Equal([bunny], Ids(apart));
        Assert.Equal([Show], Ids((await replica.ReadAsync(db => CatalogRows.Titles(db, Admin, ItemKind.Show))).Browsed));
    }

    [Fact]
    public async Task MarksCountAShowItsSeasonsAndItsTitles()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;

        var marks = await replica.ReadAsync(db =>
        {
            var items = ReplicaRows.ItemsByIds(db, Admin, [Started, Show, Season, Watched, Next]);
            return (Named: ReplicaMarks.Read(db, Admin, items), All: ReplicaMarks.Read(db, Admin, items, everything: true));
        });

        foreach (var read in new[] { marks.Named, marks.All })
        {
            Assert.Equal(new Mark(15, Unwatched: 1, LastPlayed: read[Started].LastPlayed), read[Started]);
            Assert.Equal((1, 1), (read[Show].Seasons, read[Show].Unwatched));
            Assert.Equal(1, read[Season].Unwatched);
            Assert.Equal((100, 0), (read[Watched].Step, read[Watched].Unwatched));
            Assert.Equal(Mark.None, read[Next]);
        }
    }

    [Fact]
    public async Task APersonIsMetThroughWhatTheProfileBrowses()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var (ann, stranger) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Seed(replica, db =>
        {
            db.Execute("INSERT INTO person (id, tmdb_id, name) VALUES (?1, 5, 'Ann'), (?2, 6, 'Stranger')", ann, stranger);
            foreach (var item in new[] { Started, Show })
                db.Execute("INSERT INTO credit (id, item_id, person_id, kind, position) VALUES (?1, ?2, ?3, 'cast', 0)", Guid.CreateVersion7(), item, ann);
        });

        await replica.ReadAsync(db =>
        {
            Assert.Equal("Ann", CatalogRows.Person(db, Kid, ann)?.Name);
            Assert.Equal([Show, Started], Ids(CatalogRows.Credited(db, Admin, ann)));
            Assert.Equal([Started], Ids(CatalogRows.Credited(db, Kid, ann)));
            // An adult browsing everything meets whom TMDB names; a kid only whom its titles credit.
            Assert.NotNull(CatalogRows.Person(db, Admin, stranger));
            Assert.Null(CatalogRows.Person(db, Kid, stranger));
            return 0;
        });
    }

    [Fact]
    public async Task CollectionsCountWhatTheProfileBrowses()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var (lanterns, single, older) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.Empty);
        await Seed(replica, db =>
        {
            older = Movie(db, "Lantern Begins", year: 1999);
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Lanterns'), (?2, 'Single')", lanterns, single);
            db.Execute("INSERT INTO collection_movie VALUES (?1, ?2), (?1, ?3), (?4, ?2)", lanterns, Started, older, single);
        });

        var admin = Assert.Single(await replica.ReadAsync(db => CatalogRows.Collections(db, Admin)));
        Assert.Equal((lanterns, 2, 2, true), (admin.Id!.Value, admin.MovieCount!.Value, admin.UnwatchedCount!.Value, admin.InProgress!.Value));
        Assert.Equal(Core.Format.WatchSteps.Container(2, 0, true), admin.WatchStep);
        // The kid browses the started movie alone.
        Assert.Equal(1, Assert.Single(await replica.ReadAsync(db => CatalogRows.Collections(db, Kid, lanterns))).MovieCount);
        // A bare year sorts before a full date.
        Assert.Equal([older, Started], Ids(await replica.ReadAsync(db => CatalogRows.CollectionMovies(db, Admin, lanterns))));
        Assert.Equal([Started], Ids(await replica.ReadAsync(db => CatalogRows.CollectionMovies(db, Kid, lanterns))));
    }

    [Fact]
    public async Task AnOccasionPagesTheTitlesTheProfileBrowsesByTitle()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var occasion = Guid.CreateVersion7();
        await Seed(replica, db =>
        {
            db.Execute("INSERT INTO occasion (id, name) VALUES (?1, 'Lights')", occasion);
            db.Execute("INSERT INTO occasion_item VALUES (?1, ?2), (?1, ?3)", occasion, Started, Show);
        });

        await replica.ReadAsync(db =>
        {
            Assert.Equal([Show], Ids(CatalogRows.OccasionMembers(db, Admin, occasion, 1, 0)));
            Assert.Equal([Started], Ids(CatalogRows.OccasionMembers(db, Admin, occasion, 1, 1)));
            Assert.Equal([Started], Ids(CatalogRows.OccasionMembers(db, Kid, occasion, 10, 0)));
            return 0;
        });
    }

    [Fact]
    public async Task SearchFindsWhatTheProfileBrowsesAndMeets()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var (ann, nolan) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Seed(replica, db =>
        {
            db.Execute("INSERT INTO person (id, tmdb_id, name) VALUES (?1, 5, 'Nolan'), (?2, 6, 'Ann')", nolan, ann);
            Movie(db, "Plan", "adults");
        });

        await replica.ReadAsync(db =>
        {
            // Through the full-text index, then under three characters without it; a title starting with the text comes first.
            Assert.Equal([Started], Ids(CatalogRows.Search(db, Admin, "lant", 20).Items));
            var (items, people) = CatalogRows.Search(db, Admin, "la", 20);
            Assert.Equal(["Lantern", "Plan"], items.Select(i => i.ParsedTitle));
            Assert.Equal([nolan], people.Select(p => p.Id!.Value));
            Assert.Equal(["Lantern"], CatalogRows.Search(db, Admin, "la", 1).Items.Select(i => i.ParsedTitle));
            Assert.Equal([Show], Ids(CatalogRows.Search(db, Admin, "alpha", 20).Items.Where(i => i.Kind == ItemKind.Show)));
            Assert.Empty(CatalogRows.Search(db, Kid, "alpha", 20).Items);
            return 0;
        });
    }
}
