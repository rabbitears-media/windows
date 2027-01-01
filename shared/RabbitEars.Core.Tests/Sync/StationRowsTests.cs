using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Stations;
using static RabbitEars.Core.Tests.Stations.StationKit;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>Stations and their programs as the replica reads them, for the profile that sees them.</summary>
public class StationRowsTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-31T15:20:00Z");

    private static async Task<Replica> Seeded(Scratch scratch, Action<SqliteConnection, ReplicaChanges> body)
    {
        var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        await replica.WriteAsync(db =>
        {
            var changes = new ReplicaChanges();
            body(db, changes);
            return (0, changes);
        });
        return replica;
    }

    private static Task<List<Station>> Read(Replica replica, Guid? profile = null, PlaylistKind? kind = null, TimeZoneInfo? zone = null) =>
        replica.ReadAsync(db => StationRows.Stations(db, profile ?? Admin, Now, zone ?? TimeZoneInfo.Utc, kind));

    [Fact]
    public async Task OwnStationsAreTheOnesTheProfileOwnsAndSeesByNameWithTheirSmartMark()
    {
        using var scratch = new Scratch();
        using var replica = await Seeded(scratch, (db, changes) =>
        {
            Station(db, changes, "zeta", "music");
            var smart = Station(db, changes, "Alpha");
            Station(db, changes, "Holo", "holograms");
            Station(db, changes, "Theirs", owner: Kid, visibility: "household");
            db.Execute("INSERT INTO smart_list (id, playlist_id, created_at) SELECT ?1, playlist_id, 1 FROM station WHERE id = ?2", Guid.CreateVersion7(), smart);
        });

        var own = await replica.ReadAsync(db => StationRows.Own(db, Admin));
        var all = await Read(replica);

        Assert.Equal([("Alpha", PlaylistKind.Movies, true, true), ("zeta", PlaylistKind.Music, true, false)], own.Select(s => (s.Name!, s.Kind!.Value, s.Mine == true, s.Smart == true)));
        Assert.Equal(all.Where(s => s.Mine == true).Select(s => (s.Id, s.Name, s.Smart)), own.Select(s => (s.Id, s.Name, s.Smart)));
    }

    [Fact]
    public async Task TheProfilesStationsComeByNameWithTheirFactsAndAKindWeDoNotKnowIsLeftOut()
    {
        using var scratch = new Scratch();
        using var replica = await Seeded(scratch, (db, changes) =>
        {
            var frights = Station(db, changes, "frights", rating: "PG-13", shuffled: true, timing: "half_hour", visibility: "household");
            db.Execute("INSERT INTO station_day VALUES (?1, 6), (?1, 1)", frights);
            db.Execute("INSERT INTO station_time VALUES (?1, ?2, 1320, 120), (?3, ?2, 540, 600)", Guid.CreateVersion7(), frights, Guid.CreateVersion7());
            Station(db, changes, "Alpha", rating: "");
            Station(db, changes, "Holo", "holograms");
            Station(db, changes, "Odd", visibility: "secret");
            Station(db, changes, "Theirs", owner: Kid, visibility: "server");
            Station(db, changes, "Hidden", owner: Kid);
            db.Execute("INSERT INTO smart_list (id, playlist_id, created_at) SELECT ?1, playlist_id, 1 FROM station WHERE name = 'Odd'", Guid.CreateVersion7());
        });

        var stations = await Read(replica);

        Assert.Equal(["Alpha", "frights", "Odd", "Theirs"], stations.Select(s => s.Name));
        var (alpha, frights, odd, theirs) = (stations[0], stations[1], stations[2], stations[3]);
        Assert.Equal((PlaylistKind.Movies, true, false, StationOrder.Playlist, StationVisibility.Private, StationTiming.Hour, null, null), (alpha.Kind, alpha.Mine, alpha.Smart, alpha.Order, alpha.Visibility, alpha.Timing, alpha.Rating, alpha.ImageUrl));
        Assert.Equal((StationOrder.Random, StationVisibility.Household, StationTiming.Half_hour, "PG-13"), (frights.Order, frights.Visibility, frights.Timing, frights.Rating));
        Assert.Equal([Weekday.Monday, Weekday.Saturday], frights.Days);
        Assert.Equal([("09:00", "10:00"), ("22:00", "02:00")], frights.Times!.Select(t => (t.From, t.To)));
        Assert.Equal((true, null), (odd.Smart, odd.Visibility));
        Assert.False(theirs.Mine);
        Assert.Equal(alpha.PlaylistId, await replica.ReadAsync(db => PlaylistOf(db, alpha.Id!.Value)));
    }

    [Fact]
    public async Task OneKindOrOneStationIsReadAlone()
    {
        using var scratch = new Scratch();
        Guid tv = default, other = default;
        using var replica = await Seeded(scratch, (db, changes) =>
        {
            Station(db, changes, "Movies");
            tv = Station(db, changes, "Sitcoms", "tv");
            other = Station(db, changes, "Hidden", owner: Kid);
        });

        Assert.Equal(["Sitcoms"], (await Read(replica, kind: PlaylistKind.Tv)).Select(s => s.Name));
        Assert.Equal("Sitcoms", (await replica.ReadAsync(db => StationRows.Get(db, Admin, tv, Now, TimeZoneInfo.Utc)))!.Name);
        Assert.Null(await replica.ReadAsync(db => StationRows.Get(db, Admin, other, Now, TimeZoneInfo.Utc)));
        Assert.Null(await replica.ReadAsync(db => StationRows.Get(db, Admin, Guid.CreateVersion7(), Now, TimeZoneInfo.Utc)));
    }

    [Fact]
    public async Task WhatIsOnIsTheProgramSpanningNowWithTheTenAfterIt()
    {
        using var scratch = new Scratch();
        var titles = new List<Guid>();
        using var replica = await Seeded(scratch, (db, changes) =>
        {
            var station = Station(db, changes, "Marvel");
            for (var i = 0; i < 13; i++) titles.Add(Movie(db, $"Film {i}"));
            // Film 2 started 20 minutes ago; the rest follow, one hour each.
            for (var i = 0; i < 13; i++) Program(db, changes, station, titles[i], Now.AddHours(i - 2).AddMinutes(-20).ToString("o"), Now.AddHours(i - 1).AddMinutes(-20).ToString("o"));
        });

        var onAir = (await Read(replica)).Single().OnAir!;

        Assert.Equal(StationStatus.On_air, onAir.Status);
        Assert.Equal((titles[2], 20 * 60_000L, 3_600_000L), (onAir.Now!.ItemId!.Value, onAir.PositionMs, onAir.Now.DurationMs));
        Assert.Equal(titles[3], onAir.Next!.ItemId);
        Assert.Equal(titles.Skip(3).Take(10), onAir.UpNext!.Select(p => p.ItemId!.Value));
        Assert.Equal((PlaylistEntryKind.Movie, "Film 2"), (onAir.Now.Kind, onAir.Now.Item!.ParsedTitle));
    }

    [Fact]
    public async Task NothingOnIsBetweenProgramsWhileOpenAndOffScheduleWhenClosed()
    {
        using var scratch = new Scratch();
        Guid closed = default;
        using var replica = await Seeded(scratch, (db, changes) =>
        {
            Station(db, changes, "Open");
            closed = Station(db, changes, "Closed");
            // Thursday the 31st; the station keeps Fridays only.
            db.Execute("INSERT INTO station_day VALUES (?1, 5)", closed);
        });

        var stations = await Read(replica);

        Assert.Equal([StationStatus.Off_schedule, StationStatus.Between_programs], stations.Select(s => s.OnAir!.Status));
        Assert.Null(stations[0].OnAir!.Now);
    }

    [Fact]
    public async Task AProgramOfATitleTheProfileMayNotBrowseIsLeftOut()
    {
        using var scratch = new Scratch();
        using var replica = await Seeded(scratch, (db, changes) =>
        {
            var station = Station(db, changes, "Mixed", owner: Kid, visibility: "server");
            Program(db, changes, station, Lantern, Now.AddMinutes(-10).ToString("o"), Now.AddMinutes(10).ToString("o"));
            Program(db, changes, station, Next_, Now.AddMinutes(10).ToString("o"), Now.AddMinutes(40).ToString("o"));
        });

        replica.Viewer = Kid;
        var kid = (await Read(replica, Kid)).Single().OnAir!;
        replica.Viewer = Admin;
        var adult = (await replica.ReadAsync(db => StationRows.Stations(db, Admin, Now, TimeZoneInfo.Utc))).Single().OnAir!;

        Assert.Equal((Lantern, null), (kid.Now!.ItemId, kid.Next));
        Assert.Equal(Next_, adult.Next!.ItemId);
    }

    private static readonly Guid Next_ = CatalogRowsTests.Next;

    [Fact]
    public async Task AnEpisodeCarriesItsShow()
    {
        using var scratch = new Scratch();
        using var replica = await Seeded(scratch, (db, changes) => Program(db, changes, Station(db, changes, "Alpha", "tv"), Next_, Now.AddMinutes(-5).ToString("o"), Now.AddMinutes(25).ToString("o")));

        var playing = (await Read(replica)).Single().OnAir!.Now!;

        Assert.Equal((PlaylistEntryKind.Episode, CatalogRowsTests.Show), (playing.Kind, playing.Show!.Id!.Value));
        Assert.Equal(Next_, playing.Item!.Id);
    }

    [Fact]
    public async Task TodayIsTheServersDayAndOnlyTheStationsProgramsOfItThatOverlapIt()
    {
        using var scratch = new Scratch();
        var titles = new Guid[4];
        Guid station = default;
        using var replica = await Seeded(scratch, (db, changes) =>
        {
            station = Station(db, changes, "Marvel");
            for (var i = 0; i < 4; i++) titles[i] = Movie(db, $"Film {i}");
            // Now is 15:20Z: still the 31st in UTC, but already 00:20 on 1 January in Tokyo (which starts at 15:00Z).
            Program(db, changes, station, titles[0], "2026-12-30T13:00:00Z", "2026-12-30T15:00:00Z");
            Program(db, changes, station, titles[1], "2026-12-31T14:00:00Z", "2026-12-31T15:30:00Z");
            Program(db, changes, station, titles[2], "2026-12-31T15:30:00Z", "2026-12-31T16:30:00Z");
            Program(db, changes, station, titles[3], "2027-01-01T14:00:00Z", "2027-01-01T16:00:00Z");
        });
        var tokyo = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo");

        var today = await replica.ReadAsync(db => StationRows.Schedule(db, Admin, station, Now, tokyo));
        var utc = await replica.ReadAsync(db => StationRows.Schedule(db, Admin, station, Now, TimeZoneInfo.Utc));

        Assert.Equal([titles[1], titles[2], titles[3]], today!.Select(p => p.ItemId!.Value));
        Assert.Equal([titles[1], titles[2]], utc!.Select(p => p.ItemId!.Value));
        Assert.Null(await replica.ReadAsync(db => StationRows.Schedule(db, Kid, station, Now, TimeZoneInfo.Utc)));
    }

    [Theory]
    [InlineData("2026-12-31T23:59:00Z", false)]
    [InlineData("2027-01-01T00:30:00Z", true)]
    [InlineData("2027-01-01T12:59:00Z", true)]
    [InlineData("2027-01-01T13:00:00Z", false)]
    public void ARangeRunsFromItsStartToItsEndInTheServersZone(string at, bool open) =>
        // 09:00 to 22:00 in Tokyo, which is UTC+9 all year.
        Assert.Equal(open, StationRows.Open([], [(9 * 60, 22 * 60)], DateTimeOffset.Parse(at), TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo")));

    [Fact]
    public void AnOpenStationWithNeitherDaysNorRangesIsAlwaysOpen() =>
        Assert.True(StationRows.Open([], [], Now, TimeZoneInfo.Utc));

    [Fact]
    public void ARangeEndingAtOrBeforeItsStartRunsPastMidnightFromTheDayItStarts()
    {
        // 22:00 to 02:00 on Fridays (5): Saturday 01:00 is still Friday's.
        IReadOnlyList<(int, int)> overnight = [(22 * 60, 2 * 60)];
        var saturday1 = DateTimeOffset.Parse("2027-01-02T01:00:00Z");
        Assert.True(StationRows.Open([5], overnight, saturday1, TimeZoneInfo.Utc));
        Assert.False(StationRows.Open([6], overnight, saturday1, TimeZoneInfo.Utc));
        Assert.False(StationRows.Open([5], overnight, DateTimeOffset.Parse("2027-01-02T03:00:00Z"), TimeZoneInfo.Utc));
        Assert.True(StationRows.Open([5], overnight, DateTimeOffset.Parse("2027-01-01T23:00:00Z"), TimeZoneInfo.Utc));
    }

    [Fact]
    public void DaysAloneKeepAllDayAndARangeEqualToItsStartIsAllDay()
    {
        var friday = DateTimeOffset.Parse("2027-01-01T13:00:00Z");
        Assert.True(StationRows.Open([5], [], friday, TimeZoneInfo.Utc));
        Assert.False(StationRows.Open([4], [], friday, TimeZoneInfo.Utc));
        Assert.True(StationRows.Open([5], [(0, 0)], friday, TimeZoneInfo.Utc));
    }

    [Fact]
    public void TheZoneDecidesWhichDayIsToday()
    {
        var tokyo = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo");
        var utcFridayEvening = DateTimeOffset.Parse("2027-01-01T20:00:00Z");
        Assert.False(StationRows.Open([5], [], utcFridayEvening, tokyo));
        Assert.True(StationRows.Open([6], [], utcFridayEvening, tokyo));
    }

    [Fact]
    public async Task ACoverShowsWhileItsTitleIsInTheStationsPlaylistAndBrowsable()
    {
        using var scratch = new Scratch();
        Guid station = default, none = default, inList = default, outside = default;
        using var replica = await Seeded(scratch, (db, changes) =>
        {
            station = Station(db, changes, "Marvel");
            var playlist = PlaylistOf(db, station);
            none = Station(db, changes, "Plain");
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank) VALUES (?1, ?2, ?3, 'a')", Guid.CreateVersion7(), playlist, Lantern);
            (inList, outside) = (Guid.CreateVersion7(), Guid.CreateVersion7());
            // A cover of a title not in the playlist, and of one in it.
            db.Execute("INSERT INTO cover (id, station_id, playlist_id, item_id, backdrop, created_at) VALUES (?1, ?2, ?3, ?4, 0, 1)", outside, none, PlaylistOf(db, none), Lantern);
            db.Execute("INSERT INTO cover (id, station_id, playlist_id, item_id, backdrop, created_at) VALUES (?1, ?2, ?3, ?4, 0, 1)", inList, station, playlist, Lantern);
        });

        var stations = (await Read(replica)).ToDictionary(s => s.Name!);

        Assert.Equal($"/api/v2/stations/{station}/image?v={inList}", stations["Marvel"].ImageUrl);
        Assert.Null(stations["Plain"].ImageUrl);
    }

    [Fact]
    public async Task SongAndVideoProgramsCarryWhatTheyShow()
    {
        using var scratch = new Scratch();
        using var replica = await Seeded(scratch, (db, changes) =>
        {
            var library = Guid.CreateVersion7();
            Guid Node(string kind, string title, Guid? parent = null, Guid? artist = null)
            {
                var id = Guid.CreateVersion7();
                db.Execute("INSERT INTO item (id, library_id, parent_id, kind, parsed_title, artist_id) VALUES (?1, ?2, ?3, ?4, ?5, ?6)", id, library, parent, kind, title, artist);
                return id;
            }
            var (artist, guest) = (Node("artist", "The Band"), Node("artist", "Guest"));
            var album = Node("album", "First", artist);
            var (song, featured) = (Node("song", "Salt", album), Node("song", "Ember", album, guest));
            var (channel, video) = (Node("channel", "Space"), default(Guid));
            video = Node("video", "Launch", channel);
            var music = Station(db, changes, "Lofi", "music");
            var clips = Station(db, changes, "Clips", "youtube");
            Program(db, changes, music, song, Now.AddMinutes(-1).ToString("o"), Now.AddMinutes(3).ToString("o"));
            Program(db, changes, music, featured, Now.AddMinutes(3).ToString("o"), Now.AddMinutes(6).ToString("o"));
            Program(db, changes, clips, video, Now.AddMinutes(-1).ToString("o"), Now.AddMinutes(9).ToString("o"));
        });

        var stations = (await Read(replica)).ToDictionary(s => s.Name!);

        var music = stations["Lofi"].OnAir!;
        Assert.Equal(("Salt", "The Band", "First"), (music.Now!.Song!.Title, music.Now.Song.ArtistName, music.Now.Song.AlbumTitle));
        Assert.Equal(("Ember", "Guest"), (music.Next!.Song!.Title, music.Next.Song.ArtistName));
        Assert.Equal(("Launch", "Space", PlaylistEntryKind.Video), (stations["Clips"].OnAir!.Now!.Video!.Title, stations["Clips"].OnAir!.Now!.Video!.ChannelTitle, stations["Clips"].OnAir!.Now!.Kind));
    }

    [Fact]
    public async Task ATitlesArtIsWhatTheProfileIsShown()
    {
        using var scratch = new Scratch();
        using var replica = await Seeded(scratch, (db, changes) =>
        {
            db.Execute("UPDATE shown_metadata SET backdrop_path = '/b.jpg', backdrop_from = 'tmdb' WHERE item_id = ?1", Lantern);
            Program(db, changes, Station(db, changes, "Marvel"), Lantern, Now.AddMinutes(-1).ToString("o"), Now.AddMinutes(5).ToString("o"));
        });

        var item = (await Read(replica)).Single().OnAir!.Now!.Item!;

        Assert.Equal(("/api/v2/artwork/w1280/b.jpg", "Lantern"), (item.BackdropUrl, item.Metadata!.Title));
    }
}
