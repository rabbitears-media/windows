using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Music;
using RabbitEars.Core.Tests.Sync;
using RabbitEars.Core.YouTube;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.Fixtures;
using static RabbitEars.Core.Tests.Stations.StationKit;

namespace RabbitEars.Core.Tests.Browse;

public class KindViewsTests
{
    private static SignedIn SignIn(Me? me = null) => new FakeServer().SignIn(me ?? AdultMe(), time: At("2026-12-31T15:20:00Z"));

    [Fact]
    public async Task AnAdultIsOfferedPlaylistsAsTheyShowAndOnlyMoviesHaveCollections()
    {
        var signedIn = SignIn();
        var movies = new KindViews(signedIn, PlaylistKind.Movies, true);
        var tv = new KindViews(signedIn, PlaylistKind.Tv, false);
        Assert.False(movies.OffersPlaylists);
        await movies.AppearAsync();
        await tv.AppearAsync();
        Assert.True(movies.OffersPlaylists);
        Assert.True(tv.OffersPlaylists);

        movies.Choose(ListsView.Collections);
        tv.Choose(ListsView.Collections);

        Assert.Equal(ListsView.Collections, movies.Current);
        Assert.Null(tv.Current);
        Assert.Null(tv.Collections);
    }

    [Fact]
    public async Task OnlyTheListInViewReadsAndTheOthersReadWhenChosen()
    {
        var signedIn = SignIn();
        await WriteAsync(signedIn, (db, changes) =>
        {
            SeedList(db, "Road", "music");
            Station(db, changes, "Radio", "music");
        });
        var views = new KindViews(signedIn, PlaylistKind.Music, false);
        await views.AppearAsync();
        Assert.Empty(views.Playlists.Tiles);
        Assert.Empty(views.Stations.Tiles);

        views.Choose(ListsView.Stations);
        await Until(() => views.Stations.Tiles.Count == 1);
        Assert.Empty(views.Playlists.Tiles);

        views.Choose(ListsView.Playlists);
        await Until(() => views.Playlists.Tiles.Count == 1);
        Assert.Equal(("Road", "Radio"), (views.Playlists.Tiles[0].Card.Title, views.Stations.Tiles[0].Card.Title));

        // A hidden list reads nothing until it is chosen again.
        await WriteAsync(signedIn, (db, changes) => Station(db, changes, "Lofi", "music"));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Single(views.Stations.Tiles);
        views.Choose(ListsView.Stations);
        await Until(() => views.Stations.Tiles.Count == 2);
    }

    [Fact]
    public async Task AListChosenWhileThePageIsHiddenReadsOnceItShowsAgain()
    {
        var signedIn = SignIn();
        await WriteAsync(signedIn, (db, _) => SeedList(db, "Road", "music"));
        var views = new KindViews(signedIn, PlaylistKind.Music, false);
        await views.AppearAsync();
        views.Disappear();

        views.Choose(ListsView.Playlists);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(ListsView.Playlists, views.Current);
        Assert.Empty(views.Playlists.Tiles);

        await views.AppearAsync();
        Assert.Single(views.Playlists.Tiles);
    }

    [Fact]
    public async Task AKidIsOfferedPlaylistsOnceOneOfTheKindIsListedAndLosesThemWhenItGoes()
    {
        var signedIn = SignIn(KidMe());
        Guid road = default;
        await WriteAsync(signedIn, (db, _) =>
        {
            road = SeedList(db, "Road", "music", SyncKit.Kid);
            SeedList(db, "Lost", "tv", SyncKit.Admin);
        });
        var music = new KindViews(signedIn, PlaylistKind.Music, false);
        var youtube = new KindViews(signedIn, PlaylistKind.Youtube, false);

        await music.AppearAsync();
        await youtube.AppearAsync();

        Assert.True(music.OffersPlaylists);
        Assert.False(youtube.OffersPlaylists);
        music.Choose(ListsView.Playlists);
        Assert.Equal(ListsView.Playlists, music.Current);

        await WriteAsync(signedIn, (db, changes) =>
        {
            db.Execute("DELETE FROM playlist WHERE id = ?1", road);
            changes.Add("playlist", new RowKey(road));
        });
        await Until(() => !music.OffersPlaylists);
        Assert.Null(music.Current);
    }

    [Fact]
    public async Task AHiddenPageFollowsNothing()
    {
        var signedIn = SignIn(KidMe());
        var views = new KindViews(signedIn, PlaylistKind.Music, false);
        await views.AppearAsync();
        views.Disappear();

        await WriteAsync(signedIn, (db, changes) =>
        {
            changes.Add("playlist", new RowKey(SeedList(db, "Road", "music", SyncKit.Kid)));
        });
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.False(views.OffersPlaylists);
    }

    public static TheoryData<Route, PlaylistKind> Pages => new()
    {
        { new LibraryRoute(LibraryKind.Movies), PlaylistKind.Movies },
        { new LibraryRoute(LibraryKind.Tv), PlaylistKind.Tv },
        { new YouTubeRoute(), PlaylistKind.Youtube },
    };

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task EveryLibraryPageShowsItsKindsListWhileItShowsItself(Route route, PlaylistKind kind)
    {
        var signedIn = SignIn();
        await WriteAsync(signedIn, (db, _) => SeedList(db, "Mine", PlaylistRows.Name(kind)));
        var page = Screens.Create(route, signedIn);
        var views = page is LibraryViewModel library ? library.Views : ((YouTubeViewModel)page).Views;

        await page.AppearAsync();
        views.Choose(ListsView.Playlists);
        await Until(() => views.Playlists.Tiles.Count == 1);
        Assert.Equal("Mine", views.Playlists.Tiles[0].Card.Title);
        Assert.True(views.Playlists.IsShown);

        page.Disappear();
        Assert.False(views.Playlists.IsShown);
    }

    [Fact]
    public async Task TheMusicPageShowsItsListsWhileItShowsItself()
    {
        var rig = new MusicRig();
        await rig.SeedAsync();
        await WriteAsync(rig.SignedIn, (db, _) => SeedList(db, "Road", "music"));
        var page = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);

        await page.AppearAsync();
        page.Views.Choose(ListsView.Playlists);
        await Until(() => page.Views.Playlists.Tiles.Count == 1);
        Assert.Equal("Road", page.Views.Playlists.Tiles[0].Card.Title);

        page.Disappear();
        Assert.False(page.Views.Playlists.IsShown);
    }
}
