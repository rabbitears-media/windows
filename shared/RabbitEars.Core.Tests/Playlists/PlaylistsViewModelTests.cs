using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.Fixtures;
using static RabbitEars.Core.Tests.Stations.StationKit;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Playlists;

public class PlaylistsViewModelTests
{
    private static (FakeServer Server, SignedIn SignedIn) SignIn(Me? me = null)
    {
        var server = new FakeServer();
        return (server, server.SignIn(me ?? AdultMe()));
    }

    [Fact]
    public async Task PlaylistsAreListedByKindWithWhatTheirTilesSay()
    {
        var (server, signedIn) = SignIn();
        Guid weekend = default, lost = default;
        await WriteAsync(signedIn, (db, _) =>
        {
            weekend = SeedList(db, "Weekend", items: [SeedTitle(db, "A"), SeedTitle(db, "B", runtimeMs: 7_200_000), SeedTitle(db, "C")]);
            lost = SeedList(db, "Lost", "tv", owner: RabbitEars.Core.Tests.Sync.SyncKit.Kid);
            SeedShare(db, lost, Admin, "read");
            SeedList(db, "Road", "music");
            SeedList(db, "Clips", "youtube", smart: true);
            SeedList(db, "Odd", "holograms");
        });
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());

        await vm.AppearAsync();

        var tile = Assert.Single(vm.Movies);
        Assert.Equal(("3 movies · 5h 20m", CardShape.Poster, 0, new PlaylistRoute(weekend)), (tile.Card.Subtitle, tile.Card.Shape, tile.Card.WatchStep, tile.Card.Route));
        var shared = Assert.Single(vm.Tv);
        Assert.Equal((lost, "0 episodes · 0m\nShared by Kit", true), (shared.Id, shared.Card.Subtitle, shared.IsShared));
        Assert.Equal(CardShape.Square, Assert.Single(vm.Music).Card.Shape);
        var clips = Assert.Single(vm.YouTube);
        Assert.Equal((true, CardShape.Landscape), (clips.IsSmart, clips.Card.Shape));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task ARouteWithAKindListsOnlyThatKindsPlaylistsInTiles()
    {
        var (_, signedIn) = SignIn();
        await WriteAsync(signedIn, (db, _) =>
        {
            SeedList(db, "Weekend");
            SeedList(db, "Road", "music");
            SeedList(db, "Lofi", "music");
            SeedList(db, "Clips", "youtube");
        });
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute(PlaylistKind.Music));

        await vm.AppearAsync();

        Assert.Equal(["Lofi", "Road"], vm.Tiles.Select(t => t.Card.Title));
        Assert.Empty(vm.Movies.Concat(vm.Tv).Concat(vm.Music).Concat(vm.YouTube));
    }

    [Fact]
    public async Task ARouteWithoutAKindLeavesTilesEmpty()
    {
        var (_, signedIn) = SignIn();
        await WriteAsync(signedIn, (db, _) => SeedList(db, "Weekend"));
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());
        await vm.AppearAsync();
        Assert.Empty(vm.Tiles);
        Assert.Single(vm.Movies);
    }

    [Fact]
    public async Task NamesAndListsAgreeWithTheListing()
    {
        var (_, signedIn) = SignIn(KidMe());
        await WriteAsync(signedIn, (db, _) =>
        {
            var mine = SeedList(db, "beta", "tv", RabbitEars.Core.Tests.Sync.SyncKit.Kid);
            SeedList(db, "Alpha", "music", RabbitEars.Core.Tests.Sync.SyncKit.Kid, smart: true);
            SeedShare(db, mine, Admin, "read");
            SeedList(db, "Odd", "holograms", RabbitEars.Core.Tests.Sync.SyncKit.Kid);
            SeedList(db, "Theirs", "movies", Admin);
        });

        var (listing, names, movies, tv) = await signedIn.Sync.Replica.ReadAsync(db => (
            PlaylistRows.Listing(db, RabbitEars.Core.Tests.Sync.SyncKit.Kid), PlaylistRows.Names(db, RabbitEars.Core.Tests.Sync.SyncKit.Kid),
            PlaylistRows.Lists(db, RabbitEars.Core.Tests.Sync.SyncKit.Kid, PlaylistKind.Movies), PlaylistRows.Lists(db, RabbitEars.Core.Tests.Sync.SyncKit.Kid, PlaylistKind.Tv)));

        Assert.Equal(["Alpha", "beta"], names.Select(p => p.Name));
        Assert.Equal(listing.Select(p => (p.Id, p.Name, p.Kind, p.Shared, p.Smart)), names.Select(p => (p.Id, p.Name, p.Kind, p.Shared, p.Smart)));
        Assert.Equal((false, true), (movies, tv));
    }

    [Fact]
    public async Task EveryPlaylistIsListed()
    {
        var (_, signedIn) = SignIn();
        await WriteAsync(signedIn, (db, _) =>
        {
            for (var n = 0; n < 250; n++) SeedList(db, $"List {n}");
        });
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());
        await vm.AppearAsync();
        Assert.Equal(250, vm.Movies.Count);
    }

    [Fact]
    public async Task OnlyAnAdultMakesPlaylists()
    {
        Assert.True(new PlaylistsViewModel(SignIn().SignedIn, new PlaylistsRoute()).CanCreate);
        var kid = new PlaylistsViewModel(SignIn(KidMe()).SignedIn, new PlaylistsRoute());
        Assert.False(kid.CanCreate);
        await kid.AppearAsync();
        Assert.Empty(kid.Movies);
    }

    [Fact]
    public async Task CreatingQueuesTheTrimmedNameAndKindAndShowsItAtOnce()
    {
        var (_, signedIn) = SignIn();
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());
        await vm.AppearAsync();

        Assert.False(await vm.CreateAsync(PlaylistKind.Movies, "  "));
        Assert.Empty(await signedIn.Sync.Replica.ReadAsync(db => PlaylistRows.Listing(db, Admin)));
        Assert.True(await vm.CreateAsync(PlaylistKind.Tv, "  Friday "));

        Assert.Equal("Friday", Assert.Single(vm.Tv).Card.Title);
        Assert.Null(vm.CreateError);
    }

    [Fact]
    public async Task ANameOfMoreThanAHundredCharactersIsCut()
    {
        var (_, signedIn) = SignIn();
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());
        await vm.AppearAsync();
        Assert.True(await vm.CreateAsync(PlaylistKind.Movies, new string('x', 150)));
        Assert.Equal(100, Assert.Single(vm.Movies).Card.Title.Length);
    }

    [Fact]
    public async Task APlaylistOrWatchChangeMovesATileButAStationChangeDoesNot()
    {
        var (_, signedIn) = SignIn();
        Guid list = default, title = default;
        await WriteAsync(signedIn, (db, _) =>
        {
            title = SeedTitle(db, "A");
            list = SeedList(db, "Weekend", items: title);
        });
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());
        await vm.AppearAsync();

        await WriteAsync(signedIn, (db, changes) =>
        {
            db.Execute("UPDATE playlist SET name = 'Renamed' WHERE id = ?1", list);
            changes.Add("station", new RowKey(Guid.CreateVersion7()));
        });
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal("Weekend", vm.Movies[0].Card.Title);

        await WriteAsync(signedIn, (db, changes) => changes.Add("playlist", new RowKey(list)));
        await Until(() => vm.Movies[0].Card.Title == "Renamed");

        await signedIn.Sync.Queue.PutWatchStatesAsync(true, [title], Admin);
        await Until(() => vm.Movies[0].Card.WatchStep != 0);
    }

    [Fact]
    public async Task OpeningATileGoesToItsPlaylist()
    {
        var (_, signedIn) = SignIn();
        Guid list = default;
        await WriteAsync(signedIn, (db, _) => list = SeedList(db, "Weekend"));
        var trail = new Trail(signedIn);
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());
        await vm.AppearAsync();
        vm.OpenCommand.Execute(vm.Movies[0]);
        Assert.Equal(new PlaylistRoute(list), Assert.Single(trail.Routes));
    }

    [Fact]
    public async Task ATilesMenuReadsItsPlaylistAndItsDeleteLeavesThisScreenBe()
    {
        var (_, signedIn) = SignIn();
        Guid list = default;
        await WriteAsync(signedIn, (db, _) =>
        {
            list = SeedList(db, "Weekend", items: SeedTitle(db, "A"));
            db.Execute("INSERT INTO favorite_playlist (account_id, playlist_id, created_at) VALUES (?1, ?2, 1)", Admin, list);
        });
        var trail = new Trail(signedIn);
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());
        await vm.AppearAsync();

        using var menu = await vm.ReadMenuAsync(Assert.Single(vm.Movies));
        Assert.Equal(("Weekend", "Unfavorite", true, new AddTarget(PlaylistKind.Movies, PlaylistId: list)), (menu.Name, menu.FavoriteLabel, menu.CanManage, menu.Adds));
        await menu.DeleteCommand.ExecuteAsync(null);

        Assert.Empty(await signedIn.Sync.Replica.ReadAsync(db => PlaylistRows.Listing(db, Admin)));
        Assert.Equal((null, 0), (menu.ActionError, trail.Backs));
    }

    private static Task Until(Func<bool> condition) => RabbitEars.Core.Tests.Sync.SyncKit.Until(condition);
}
