using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Stations;
using static RabbitEars.Core.Tests.Music.MusicRig;

namespace RabbitEars.Core.Tests.Music;

/// <summary>The replica's stations with music programs.</summary>
public class StationSongRowsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 31, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AStationsSongsComeFromTheReplicaWithTheirAlbumArtistAndLength()
    {
        var rig = new MusicRig();
        await rig.SeedAsync();
        Guid music = default;
        await StationKit.WriteAsync(rig.SignedIn, (db, changes) =>
        {
            music = StationKit.Station(db, changes, "Radio", "music");
            StationKit.Program(db, changes, music, Id(11), "2026-12-31T17:59:00Z", "2026-12-31T18:03:00Z");
            StationKit.Program(db, changes, music, Id(21), "2026-12-31T18:03:00Z", "2026-12-31T18:07:00Z");
        });

        var station = await StationKit.ReadAsync(rig.SignedIn, db => StationRows.Get(db, Profile, music, Start, TimeZoneInfo.Utc));

        var song = station!.OnAir!.Now!.Song!;
        Assert.Equal(("15 Step", "Radiohead", Id(1), Id(500), 245000), (song.Title, song.ArtistName, song.AlbumId, song.AlbumArtistId, song.DurationMs));
        Assert.Equal("Burn the Witch", Assert.Single(station.OnAir.UpNext!).Song!.Title);
    }
}
