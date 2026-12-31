using Microsoft.Kiota.Abstractions;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Tests.Format;

public class TitlesTests
{
    private static Item Movie(string? title = "Dune", int? runtime = 155, int? year = 2021, Date? release = null) => new()
    {
        Kind = ItemKind.Movie,
        ParsedTitle = "dune.2021",
        ParsedYear = year,
        Metadata = new ItemMetadata { Title = title, RuntimeMinutes = runtime, ReleaseDate = release },
    };

    private static Item Episode(int? season, int? episode, string? title, int? runtime = 28, Date? release = null, string? show = "Silicon Valley") => new()
    {
        Kind = ItemKind.Episode,
        SeasonNumber = season,
        EpisodeNumber = episode,
        ShowTitle = show,
        ParsedTitle = title,
        Metadata = new ItemMetadata { RuntimeMinutes = runtime, ReleaseDate = release },
    };

    [Fact]
    public void ShowsTheMetadataTitleElseTheParsedOne()
    {
        Assert.Equal("Dune", Titles.Title(Movie()));
        Assert.Equal("dune.2021", Titles.Title(Movie(title: null)));
        Assert.Equal("", Titles.Title(new Item()));
    }

    [Fact]
    public void ShowsTheParsedYearElseTheReleaseYear()
    {
        Assert.Equal(2021, Titles.Year(Movie(year: 2021, release: new Date(2022, 1, 1))));
        Assert.Equal(2022, Titles.Year(Movie(year: null, release: new Date(2022, 1, 1))));
        Assert.Null(Titles.Year(Movie(year: null)));
        Assert.Equal("Dune (2021)", Titles.WithYear("Dune", 2021));
        Assert.Equal("Dune", Titles.WithYear("Dune", null));
    }

    [Fact]
    public void NamesASeason()
    {
        Assert.Equal("Season 2", Titles.SeasonTitle(new Item { SeasonNumber = 2, ParsedTitle = "Season 02" }));
        Assert.Equal("Specials", Titles.SeasonTitle(new Item { SeasonNumber = 0, ParsedTitle = "Specials" }));
        Assert.Equal("Extras", Titles.SeasonTitle(new Item { ParsedTitle = "Extras" }));
    }

    [Fact]
    public void CodesAnEpisode()
    {
        Assert.Equal("S1 E5", Titles.EpisodeCode(Episode(1, 5, "x")));
        Assert.Equal("S0 E0", Titles.EpisodeCode(Episode(null, null, "x")));
        Assert.Equal("S12 E103", Titles.EpisodeCode(Episode(12, 103, "x")));
    }

    [Theory]
    [InlineData("S01E05", 1, 5, null)]
    [InlineData("s1e5", 1, 5, null)]
    [InlineData(" S 01 E 05 ", 1, 5, null)]
    [InlineData("S01E06", 1, 5, "S01E06")]
    [InlineData("S02E05", 1, 5, "S02E05")]
    [InlineData("S01E05", null, 5, "S01E05")]
    [InlineData("S00E05", null, 5, null)]
    [InlineData("Pilot", 1, 1, "Pilot")]
    [InlineData("Season 1 Episode 5", 1, 5, "Season 1 Episode 5")]
    [InlineData("SE5", 1, 5, "SE5")]
    [InlineData("S1E", 1, 5, "S1E")]
    [InlineData("S1E5x", 1, 5, "S1E5x")]
    [InlineData("S1E5E", 1, 5, "S1E5E")]
    [InlineData("", 1, 5, "")]
    public void LeavesOutAnEpisodeTitleThatIsOnlyItsCode(string title, int? season, int? episode, string? shown) =>
        Assert.Equal(shown, Titles.EpisodeTitle(Episode(season, episode, title)));

    [Fact]
    public void RatesWhatHasARating()
    {
        Assert.Equal("PG-13", Titles.ContentRating(new Item { Metadata = new ItemMetadata { ContentRating = "PG-13" } }));
        Assert.Null(Titles.ContentRating(new Item { Metadata = new ItemMetadata { ContentRating = "" } }));
        Assert.Null(Titles.ContentRating(new Item()));
        Assert.Null(Titles.ContentRating(null));
    }

    [Fact]
    public void LinesAMovie()
    {
        Assert.Equal("2h 35m · 2021", Titles.MovieLine(Movie()));
        Assert.Equal("2021", Titles.MovieLine(Movie(runtime: null)));
        Assert.Equal("2h 35m", Titles.MovieLine(Movie(year: null)));
        Assert.Equal("", Titles.MovieLine(Movie(runtime: 0, year: null)));
    }

    [Fact]
    public void LinesAShow()
    {
        var show = new Item { Kind = ItemKind.Show, Metadata = new ItemMetadata { RuntimeMinutes = 49 } };
        Assert.Equal("49m · 3 seasons", Titles.ShowLine(show, 3));
        Assert.Equal("49m · 1 season", Titles.ShowLine(show, 1));
        Assert.Equal("49m", Titles.ShowLine(show, 0));
    }

    [Fact]
    public void LinesASeasonWithTheRuntimeAndYearItCanFind()
    {
        var own = new Item { Kind = ItemKind.Season, Metadata = new ItemMetadata { RuntimeMinutes = 45, ReleaseDate = new Date(2019, 3, 1) } };
        Assert.Equal("45m · 10 episodes · 2019", Titles.SeasonLine(own, 10, typicalMinutes: 60));

        var bare = new Item { Kind = ItemKind.Season, FirstEpisodeYear = 2020 };
        var first = Episode(1, 1, "x", runtime: 30, release: new Date(2021, 5, 5));
        Assert.Equal("1h · 1 episode · 2021", Titles.SeasonLine(bare, 1, typicalMinutes: 60, firstEpisode: first));
        Assert.Equal("1h · 1 episode · 2020", Titles.SeasonLine(bare, 1, typicalMinutes: 60, firstEpisode: Episode(1, 1, "x")));
        Assert.Equal("30m · 2 episodes · 2021", Titles.SeasonLine(new Item { FirstEpisodeYear = 2020 }, 2, firstEpisode: first));
        Assert.Equal("2020", Titles.SeasonLine(bare, 0));
        Assert.Equal("", Titles.SeasonLine(new Item(), 0));
    }

    [Fact]
    public void LinesAnEpisodeByItsContext()
    {
        var episode = Episode(1, 2, "x", release: new Date(1999, 10, 31));
        Assert.Equal("28m · Oct 31, 1999", Titles.EpisodeLine(episode, inContext: true));
        Assert.Equal("28m · Silicon Valley", Titles.EpisodeLine(episode, inContext: false));
        Assert.Equal("28m · Silicon Valley · 12m left", Titles.EpisodeLine(episode, inContext: false, left: "12m left"));
        Assert.Equal("28m · 12m left", Titles.EpisodeLine(Episode(1, 2, "x", show: null), inContext: false, left: "12m left"));
    }

    [Fact]
    public void LinesAVideo()
    {
        var video = new YouTubeVideo { DurationMs = 1_085_000, PublishedOn = new Date(2026, 12, 30), ChannelTitle = "ThePrimeagen" };
        var today = new DateOnly(2026, 12, 31);
        Assert.Equal("18m 5s · yesterday · ThePrimeagen", Titles.VideoLine(video, inChannel: false, today));
        Assert.Equal("18m 5s · yesterday", Titles.VideoLine(video, inChannel: true, today));
        Assert.Equal("", Titles.VideoLine(new YouTubeVideo(), inChannel: true, today));
    }
}
