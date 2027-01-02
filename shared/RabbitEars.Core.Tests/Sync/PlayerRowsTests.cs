using System.Text.Json;
using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>The video player's reads: titles, the profile's settings, skip segments and what follows a title.</summary>
public class PlayerRowsTests
{
    private static readonly Guid File = Guid.Parse("01a2d45c-7107-70d4-9276-08aeda967157");

    /// <summary>A movie of Lantern's library named title, with no file, so none of its files is missing.</summary>
    internal static void Movie(SqliteConnection db, Guid id, string title, int year) =>
        db.Execute("INSERT INTO item (id, library_id, kind, parsed_title, parsed_year) SELECT ?1, library_id, 'movie', ?2, ?3 FROM item WHERE id = ?4",
            id, title, year, Started);

    /// <summary>A playlist the admin owns holding items, in order.</summary>
    internal static void Playlist(SqliteConnection db, Guid id, string name, params Guid[] items)
    {
        db.Execute("INSERT INTO playlist (id, account_id, name, kind, station_owned, owner_id) VALUES (?1, ?2, ?3, 'movies', 0, ?2)", id, Admin, name);
        for (var i = 0; i < items.Length; i++)
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank) VALUES (?1, ?2, ?3, ?4)", Guid.CreateVersion7(), id, items[i], $"a{i}");
    }

    private static async Task<PlayerNext?> NextAsync(Replica replica, PlayRequest cur, Guid? profile = null) =>
        await replica.ReadAsync(db => PlayerRows.Next(db, profile ?? Admin, cur));

    [Fact]
    public async Task AMovieIsNamedAsGetItemNamesItWithItsEditionsRuntime()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        using var recorded = JsonDocument.Parse(Contract.Read("current", "getItem-movie.json"));
        var name = recorded.RootElement.GetProperty("metadata").GetProperty("title").GetString()!;
        var runtime = recorded.RootElement.GetProperty("editions")[0].GetProperty("runtimeMs").GetInt64();

        var title = await replica.ReadAsync(db => PlayerRows.Title(db, Admin, Started, null));

        Assert.Equal(new PlayerTitle(name, null, name, runtime, null, false), title);
    }

    [Fact]
    public async Task AnEpisodeIsNamedAsItsShowWithItsSeasonsCode()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);

        var title = await replica.ReadAsync(db => PlayerRows.Title(db, Admin, Watched, null));

        Assert.Equal(("Alpha", "S1 E1 · Alpha", "Alpha · S1 E1 · Alpha", true), (title!.Title, title.Subtitle, title.Card, title.Episode));
    }

    [Fact]
    public async Task AVideoIsNamedByItsTitleAloneAndItsFilesLength()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var (channel, video) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Seed(replica, db =>
        {
            db.Execute("INSERT INTO item (id, library_id, kind, parsed_title) SELECT ?1, library_id, 'channel', 'Woodworks' FROM item WHERE id = ?2", channel, Started);
            db.Execute("INSERT INTO item (id, library_id, parent_id, kind, parsed_title) SELECT ?1, library_id, ?2, 'video', 'Building a Canoe' FROM item WHERE id = ?3", video, channel, Started);
        });

        var title = await replica.ReadAsync(db => PlayerRows.Title(db, Admin, video, null));

        Assert.Equal(new PlayerTitle("Building a Canoe", null, "Building a Canoe", null, null, false, true), title);
    }

    [Fact]
    public async Task SettingsAreTheProfilesRowAndANeverChosenModeIsNull()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        await Seed(replica, db => db.Execute("UPDATE account SET no_autoplay = 1, audio_language = 'fr', intro_skip = 'auto', credits_skip = NULL WHERE id = ?1", Admin));

        Assert.Equal(new PlayerSettings(false, "fr", SkipMode.Auto, null), await replica.ReadAsync(db => PlayerRows.Settings(db, Admin)));
        Assert.Equal(new PlayerSettings(true, null, SkipMode.Button, SkipMode.Button), await replica.ReadAsync(db => PlayerRows.Settings(db, Kid)));
    }

    [Fact]
    public async Task SegmentsAreTheFilesByStart()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var (intro, credits) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Seed(replica, db => db.Execute("""
            INSERT INTO media_segment (id, media_file_id, kind, start_ms, end_ms, source)
            VALUES (?1, ?3, 'credits', 5300000, 5398000, 'detected'), (?2, ?3, 'intro', 0, 60000, 'chapter')
            """, credits, intro, File));

        var segments = await replica.ReadAsync(db => PlayerRows.Segments(db, File));

        Assert.Equal([(intro, MediaSegment_kind.Intro, 0L, 60000L), (credits, MediaSegment_kind.Credits, 5300000L, 5398000L)],
            segments.Select(s => (s.Id!.Value, s.Kind!.Value, s.StartMs!.Value, s.EndMs!.Value)));
    }

    [Fact]
    public async Task AnEpisodeIsFollowedByTheNextOfItsShowAndTheLastByNothing()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);

        var next = await NextAsync(replica, new PlayRequest(Watched) { PositionMs = 600000 });
        Assert.Equal(Next, next!.Request.ItemId);
        Assert.Equal(0, next.Request.PositionMs);
        Assert.Null(next.Line);
        Assert.Null(await NextAsync(replica, new PlayRequest(Next)));
    }

    [Fact]
    public async Task TheEpisodeAfterAShowsOwnPlayIsPlayedForTheShowAndAfterAnyOtherPlayIsNot()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);

        Assert.Equal(Show, (await NextAsync(replica, new PlayRequest(Watched) { ShowId = Show }))!.Request.ShowId);
        Assert.Null((await NextAsync(replica, new PlayRequest(Watched)))!.Request.ShowId);
    }

    [Fact]
    public async Task WhatFollowsAShufflePlayedAsAPlaylistOrInACollectionNeverCarriesAShowId()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var playlist = Guid.CreateVersion7();
        await Seed(replica, db => Playlist(db, playlist, "Mix", Watched, Next));

        Assert.Null((await NextAsync(replica, new PlayRequest(Watched) { ShowId = Show, Queue = [Next] }))!.Request.ShowId);
        Assert.Null((await NextAsync(replica, new PlayRequest(Watched) { ShowId = Show, PlaylistId = playlist, Index = 0 }))!.Request.ShowId);
    }

    [Fact]
    public async Task AMovieIsFollowedByTheNextOfItsFranchiseByRelease()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var (earlier, later, franchise) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await Seed(replica, db =>
        {
            Movie(db, earlier, "Ember", 1990);
            Movie(db, later, "Salt", 2030);
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Lanterns')", franchise);
            db.Execute("INSERT INTO collection_movie (collection_id, item_id) VALUES (?1, ?2), (?1, ?3), (?1, ?4)", franchise, later, Started, earlier);
            db.Execute("UPDATE item SET parsed_year = 2020 WHERE id = ?1", Started);
        });

        Assert.Equal(later, (await NextAsync(replica, new PlayRequest(Started)))!.Request.ItemId);
        Assert.Null(await NextAsync(replica, new PlayRequest(later)));

        // Local metadata alone shows no franchise.
        await Seed(replica, db => db.Execute("UPDATE server_info SET metadata_mode = 'only'"));
        Assert.Null(await NextAsync(replica, new PlayRequest(Started)));
    }

    [Fact]
    public async Task APlaylistsNextRowIsAfterItsIndexSkippingOnesWithNoFileOnDisk()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var (gone, after, playlist) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var missing = Guid.CreateVersion7();
        await Seed(replica, db =>
        {
            Movie(db, gone, "Gone", 2001);
            Movie(db, after, "After", 2002);
            db.Execute("INSERT INTO media_file (id, duration_ms, missing_at) VALUES (?1, 1000, 1)", missing);
            db.Execute("INSERT INTO edition (id, item_id) VALUES (?1, ?2)", missing, gone);
            db.Execute("INSERT INTO edition_file (edition_id, media_file_id) VALUES (?1, ?1)", missing);
            Playlist(db, playlist, "MCU Chronological", Started, gone, Started, after);
        });

        var next = await NextAsync(replica, new PlayRequest(Started) { PlaylistId = playlist, Index = 2 });
        Assert.Equal((after, playlist, 3, "4 of 4 in MCU Chronological"), (next!.Request.ItemId, next.Request.PlaylistId, next.Request.Index, next.Line));
        Assert.Null(next.Request.EditionId);

        // An index that holds another item plays on from the item's first row.
        next = await NextAsync(replica, new PlayRequest(Started) { PlaylistId = playlist, Index = 1 });
        Assert.Equal(2, next!.Request.Index);
    }

    [Fact]
    public async Task APlaylistTheProfileDoesNotReachHasNothingNext()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var playlist = Guid.CreateVersion7();
        await Seed(replica, db =>
        {
            Playlist(db, playlist, "Mine", Started, Watched);
            db.Execute("UPDATE playlist SET owner_id = ?2, account_id = ?2 WHERE id = ?1", playlist, Kid);
        });

        Assert.Null(await NextAsync(replica, new PlayRequest(Started) { PlaylistId = playlist, Index = 0 }));
    }

    [Fact]
    public async Task ACollectionsNextMovieIsByReleaseAndNamesItsPlace()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var (later, collection) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Seed(replica, db =>
        {
            Movie(db, later, "Salt", 2030);
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Lanterns')", collection);
            db.Execute("INSERT INTO collection_movie (collection_id, item_id) VALUES (?1, ?2), (?1, ?3)", collection, later, Started);
            db.Execute("UPDATE item SET parsed_year = 2020 WHERE id = ?1", Started);
        });

        var next = await NextAsync(replica, new PlayRequest(Started) { CollectionId = collection });

        Assert.Equal((later, collection, "2 of 2 in Lanterns"), (next!.Request.ItemId, next.Request.CollectionId, next.Line));
    }

    [Fact]
    public async Task AShufflesNextIsItsFirstItemTheProfileMayOpenWithTheRestBehindIt()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        var (unknown, later) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Seed(replica, db => Movie(db, later, "Salt", 2030));

        var next = await NextAsync(replica, new PlayRequest(Started) { Queue = [unknown, Next, later] });

        Assert.Equal(Next, next!.Request.ItemId);
        Assert.Equal([later], next.Request.Queue!);
        Assert.Null(await NextAsync(replica, new PlayRequest(Started) { Queue = [unknown] }));
    }
}
