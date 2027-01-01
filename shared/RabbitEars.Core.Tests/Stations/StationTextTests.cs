using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Stations;

namespace RabbitEars.Core.Tests.Stations;

public class StationTextTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-31T15:20:00Z");

    private static StationProgram Movie(string title, string starts, string ends, string? edition = null) => new()
    {
        Kind = PlaylistEntryKind.Movie,
        StartsAt = DateTimeOffset.Parse(starts),
        EndsAt = DateTimeOffset.Parse(ends),
        DurationMs = 3_600_000,
        EditionName = edition,
        Item = new Item { Kind = ItemKind.Movie, ParsedTitle = title },
    };

    private static StationOnAir OnAir(StationStatus status, StationProgram? now = null, StationProgram? next = null) =>
        new() { Status = status, Now = now, Next = next, UpNext = next is null ? [] : [next] };

    [Fact]
    public void AProgramIsNamedByItsKind()
    {
        Assert.Equal("Dune · Extended", StationText.Title(Movie("Dune", "2026-12-31T15:00:00Z", "2026-12-31T16:00:00Z", "Extended")));
        var episode = new StationProgram
        {
            Item = new Item { SeasonNumber = 2, EpisodeNumber = 5, ParsedTitle = "Pilot" },
            Show = new Item { ParsedTitle = "Severance" },
        };
        Assert.Equal("Severance · S2 E5", StationText.Title(episode));
        Assert.Equal("Salt · Ada", StationText.Title(new StationProgram { Song = new MusicSong { Title = "Salt", ArtistName = "Ada" } }));
        Assert.Equal("A talk", StationText.Title(new StationProgram { Video = new YouTubeVideo { Title = "A talk" } }));
    }

    [Fact]
    public void OnAirSaysWhatIsOnAndNextWithItsTime()
    {
        var onAir = OnAir(StationStatus.On_air, Movie("Dune", "2026-12-31T15:00:00Z", "2026-12-31T16:00:00Z"), Movie("Alien", "2026-12-31T16:00:00Z", "2026-12-31T17:30:00Z"));
        Assert.Equal(["On now: Dune", "Next: Alien at 4:00 PM"], StationText.Lines(onAir, PlaylistKind.Movies, Utc, Now));
        Assert.Equal("On now: Dune, 40m left.\nNext: Alien at 4:00 PM.", StationText.Summary(onAir, PlaylistKind.Movies, Utc, Now));
    }

    [Fact]
    public void AMusicStationsNextHasNoTimeAndTheTimeIsTheDevicesOwn()
    {
        var onAir = OnAir(StationStatus.On_air, next: new StationProgram { Song = new MusicSong { Title = "Salt", ArtistName = "Ada" }, StartsAt = Now });
        Assert.Equal(["Next: Salt · Ada"], StationText.Lines(onAir, PlaylistKind.Music, Utc, Now));
        var eastern = TimeZoneInfo.CreateCustomTimeZone("e", TimeSpan.FromHours(-5), "e", "e");
        Assert.Equal("10:20 AM", StationText.Time(Now, eastern));
    }

    [Fact]
    public void BetweenProgramsAndOffScheduleSayWhenItIsNext()
    {
        var next = Movie("Alien", "2026-12-31T16:00:00Z", "2026-12-31T17:30:00Z");
        Assert.Equal(["Up next at 4:00 PM: Alien"], StationText.Lines(OnAir(StationStatus.Between_programs, next: next), PlaylistKind.Tv, Utc, Now));
        Assert.Equal("Back today at 4:00 PM", StationText.Waiting(OnAir(StationStatus.Off_schedule, next: next), Utc, Now));
        var tomorrow = Movie("Alien", "2027-01-01T20:00:00Z", "2027-01-01T21:00:00Z");
        Assert.Equal("Back Friday at 8:00 PM", StationText.Waiting(OnAir(StationStatus.Off_schedule, next: tomorrow), Utc, Now));
        Assert.Equal("Off the air.", StationText.Summary(OnAir(StationStatus.Off_schedule), PlaylistKind.Movies, Utc, Now));
    }

    [Fact]
    public void ADayIsTheDevicesNotUtcs()
    {
        var late = Movie("Alien", "2027-01-01T01:00:00Z", "2027-01-01T02:00:00Z");
        var eastern = TimeZoneInfo.CreateCustomTimeZone("e", TimeSpan.FromHours(-5), "e", "e");
        Assert.Equal("Back today at 8:00 PM", StationText.Waiting(OnAir(StationStatus.Off_schedule, next: late), eastern, Now));
    }

    [Fact]
    public void HomesOnNowTileTunesAMusicStationIntoNowPlayingAndAnyOtherIntoThePlayer()
    {
        var id = Guid.NewGuid();
        Assert.Equal(new NowPlayingRoute(id), Cards.Station(new Station { Id = id, Kind = PlaylistKind.Music }, Utc, Now)!.Route);
        Assert.Equal(new StationPlayerRoute(id), Cards.Station(new Station { Id = id, Kind = PlaylistKind.Tv }, Utc, Now)!.Route);
    }

    [Fact]
    public void OnNowNameAndFraction()
    {
        Assert.Equal("TV: Cozy", StationText.OnNowName(new Station { Name = "Cozy", Kind = PlaylistKind.Tv }));
        var program = new StationProgram { DurationMs = 1000 };
        Assert.Equal(0.25, StationText.OnNowFraction(new StationOnAir { Now = program, PositionMs = 250 }));
        Assert.Equal(1.0, StationText.OnNowFraction(new StationOnAir { Now = program, PositionMs = 5000 }));
        Assert.Null(StationText.OnNowFraction(new StationOnAir { Now = new StationProgram { DurationMs = 0 }, PositionMs = 5 }));
        Assert.Null(StationText.OnNowFraction(new StationOnAir { Now = program }));
    }

    [Theory]
    [InlineData("20:00", "20:25", StationTiming.Hour, true)]
    [InlineData("20:05", "20:25", StationTiming.Hour, false)]
    [InlineData("20:05", "20:35", StationTiming.Half_hour, true)]
    [InlineData("20:05", "20:25", StationTiming.Half_hour, false)]
    [InlineData("22:00", "02:00", StationTiming.Hour, true)]
    [InlineData("20:05", "20:06", StationTiming.Continuous, true)]
    [InlineData("20:00", "20:00", StationTiming.Hour, true)]
    public void ARangeHoldsAStartOnlyWhenABoundaryFallsInIt(string from, string to, StationTiming timing, bool holds) =>
        Assert.Equal(holds, StationEditViewModel.Holds(from, to, timing));

    [Fact]
    public void AKindThisClientDoesNotKnowAndAProgramWithoutAStartReadAsTimedAndUntimed()
    {
        var timed = Movie("Alien", "2026-12-31T16:00:00Z", "2026-12-31T17:00:00Z");
        var untimed = new StationProgram { Item = timed.Item };
        Assert.Equal("Next: Alien at 4:00 PM", StationText.Next(OnAir(StationStatus.On_air, next: timed), null, Utc));
        Assert.Equal("Next: Alien", StationText.Next(OnAir(StationStatus.On_air, next: untimed), PlaylistKind.Movies, Utc));
        Assert.Equal("Off the air", StationText.Waiting(OnAir(StationStatus.Between_programs, next: untimed), Utc, Now));
    }
}
