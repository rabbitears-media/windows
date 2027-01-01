using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;

namespace RabbitEars.Core.Tests;

/// <summary>More menus and tile menus: the same sections, rows and order as every other client.</summary>
public class MoreMenuTests
{
    private static string[][] Menu(MenuSubject subject, bool adult = true, bool inProgress = false, bool hasProgress = false,
        bool downloads = true, MenuGoTo[]? here = null, Audience? audience = null, MenuTile? tile = null, bool watchTogether = true) =>
        [.. MoreMenu.Sections(subject, adult, inProgress, hasProgress, downloads, here, audience, tile, watchTogether)
            .Select(s => s.Select(e => e.Action == MenuAction.For ? $"For: {e.Checked?.Name}" : e.Title).ToArray())];

    [Fact]
    public void ATilesPlayKeyRunsItsMenusPlayOrResumeAndNothingWithoutOne()
    {
        Assert.Equal(new MenuEntry(MenuAction.Play, On: true),
            MoreMenu.Play(MoreMenu.Sections(MenuSubject.Movie, true, inProgress: true, tile: new(Resume: true, Watched: false, Favorite: false))));
        Assert.Equal(new MenuEntry(MenuAction.Play),
            MoreMenu.Play(MoreMenu.Sections(MenuSubject.Album, true, tile: new(Resume: false, Watched: null, Favorite: false))));
        Assert.Null(MoreMenu.Play(MoreMenu.Sections(MenuSubject.Movie, true, inProgress: true)));
    }

    [Fact]
    public void AMovieInProgressOffersStartOverDismissWatchTogetherDownloadThenAddThenFor()
    {
        Assert.Equal(
            [
                ["Start over", "Dismiss", "Watch Together", "Download"],
                ["Add to playlist", "Add to station"],
                ["For: By rating"],
            ],
            Menu(MenuSubject.Movie, inProgress: true));
    }

    [Fact]
    public void AnEpisodeGoesToItsShowAndSeasonAndWithoutDownloadsOffersNone()
    {
        Assert.Equal(
            [
                ["Watch Together"],
                ["Go to show", "Go to season", "Add to playlist", "Add to station"],
                ["For: Everyone"],
            ],
            Menu(MenuSubject.Episode, downloads: false, audience: Audience.Everyone));
    }

    [Fact]
    public void AGoToIsHiddenOnItsTargetsOwnPage()
    {
        Assert.Equal(["Go to show", "Add to playlist", "Add to station"], Menu(MenuSubject.Episode, here: [MenuGoTo.Season])[1]);
        Assert.Equal(["Go to artist", "Add to playlist", "Add to station"], Menu(MenuSubject.Song, here: [MenuGoTo.Album])[1]);
    }

    [Fact]
    public void AVideoGoesToItsChannelAndAnUnmarkedChannelIsForAdults()
    {
        Assert.Equal(
            [
                ["Watch Together", "Download"],
                ["Go to channel", "Add to playlist", "Add to station"],
                ["For: Adults"],
            ],
            Menu(MenuSubject.Video));
        Assert.Equal(ForChoice.Channels, MoreMenu.Sections(MenuSubject.Video, true, downloads: false)[^1][0].Choices);
    }

    [Fact]
    public void ASongHasDownloadThenItsArtistAndAlbumAndNoForOrWatchTogether()
    {
        Assert.Equal([["Download"], ["Go to artist", "Go to album", "Add to playlist", "Add to station"]], Menu(MenuSubject.Song, inProgress: true));
    }

    [Fact]
    public void AKidGetsNoAddingAndNoFor()
    {
        Assert.Equal([["Watch Together", "Download"], ["Go to show", "Go to season"]], Menu(MenuSubject.Episode, adult: false));
        Assert.Equal([["Go to artist"]], Menu(MenuSubject.Album, adult: false, downloads: false));
    }

    [Fact]
    public void AShowOffersWatchTogetherDownloadAddAndForButNoStartOver()
    {
        Assert.Equal(
            [
                ["Watch Together", "Download"],
                ["Add to playlist", "Add to station"],
                ["For: Kids"],
            ],
            Menu(MenuSubject.Show, inProgress: true, audience: Audience.Kids));
        Assert.Equal(["Go to show", "Add to playlist", "Add to station"], Menu(MenuSubject.Season)[1]);
        Assert.Equal(ForChoice.Titles, MoreMenu.Sections(MenuSubject.Show, true, downloads: false)[^1][0].Choices);
    }

    [Fact]
    public void MusicContainersHaveNoWatchTogether()
    {
        Assert.Equal([["Download"], ["Go to artist", "Add to playlist", "Add to station"]], Menu(MenuSubject.Album));
        Assert.Equal([["Download"], ["Add to playlist", "Add to station"]], Menu(MenuSubject.Artist));
        Assert.Equal([["Add to playlist", "Add to station"]], Menu(MenuSubject.MusicPlaylist, downloads: false));
    }

    [Fact]
    public void APlaylistWithProgressLeadsWithItsProgress()
    {
        Assert.Equal(
            [
                ["Start over", "Skip to next", "Clear progress"],
                ["Watch Together"],
                ["Add to playlist", "Add to station"],
            ],
            Menu(MenuSubject.Playlist, hasProgress: true, downloads: false));
        Assert.Equal([["Watch Together", "Download"], ["Add to playlist", "Add to station"]], Menu(MenuSubject.Playlist));
    }

    [Fact]
    public void ACollectionHasProgressAndNoFor()
    {
        Assert.Equal(
            [
                ["Start over", "Skip to next", "Clear progress"],
                ["Watch Together", "Download"],
                ["Add to playlist", "Add to station"],
            ],
            Menu(MenuSubject.Collection, hasProgress: true));
        Assert.Equal(MenuAction.StartOverProgress, MoreMenu.Sections(MenuSubject.Collection, true, hasProgress: true)[0][0].Action);
    }

    [Fact]
    public void AChannelHasThreeForChoices()
    {
        Assert.Equal(["For: Kids"], Menu(MenuSubject.Channel, audience: Audience.Kids)[^1]);
    }

    [Fact]
    public void ATileLeadsWithPlayWatchedAndFavoriteAndHasNoWatchTogether()
    {
        Assert.Equal(["Resume", "Mark as Watched", "Unfavorite"],
            Menu(MenuSubject.Movie, inProgress: true, tile: new(Resume: true, Watched: false, Favorite: true), watchTogether: false)[0]);
        Assert.Equal(["Play", "Favorite"], Menu(MenuSubject.Song, tile: new(Resume: false, Watched: null, Favorite: false))[0]);
        Assert.Equal(["Resume", "Mark as Unwatched", "Favorite"],
            Menu(MenuSubject.Playlist, hasProgress: true, tile: new(Resume: true, Watched: true, Favorite: false))[0]);
        Assert.Equal(["Start over", "Dismiss"],
            Menu(MenuSubject.Video, inProgress: true, downloads: false, tile: new(Resume: true, Watched: false, Favorite: false), watchTogether: false)[1]);
    }

    [Fact]
    public void ForMarksTheTitleOrClearsIt()
    {
        var menu = MoreMenu.Sections(MenuSubject.Movie, true, downloads: false, audience: Audience.Kids)[^1][0];
        Assert.Equal("For", menu.Title);
        Assert.Equal(new ForChoice(Audience.Kids, "Kids"), menu.Checked);
        Assert.Null(ForChoice.Titles[^1].Audience);
    }
}
