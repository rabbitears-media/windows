using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Playlists;

public class PlaylistsViewModelTests
{
    private static FakeServer ListOf(params string[] playlists) => new FakeServer().Paged(Base, playlists);

    [Fact]
    public async Task PlaylistsAreListedByKindWithWhatTheirTilesSay()
    {
        var server = ListOf(
            Playlist(1, "Weekend", extra: ",\"posterUrl\":\"/api/v2/artwork/poster/1\",\"watchStep\":40"),
            Playlist(2, "Lost", "tv", 12, extra: ",\"imageUrl\":\"/api/v2/playlists/x/image\",\"posterUrl\":\"/p\",\"shared\":true,\"ownerName\":\"Ann\""),
            Playlist(3, "Road", "music", 48),
            Playlist(4, "Clips", "youtube", 1, smart: true),
            Playlist(5, "Odd", "holograms"));
        var vm = new PlaylistsViewModel(server.SignIn(Adult()), new PlaylistsRoute());
        await vm.AppearAsync();
        var weekend = Assert.Single(vm.Movies);
        Assert.Equal(("3 movies · 6h 10m", "/api/v2/artwork/poster/1", CardShape.Poster, 40, new PlaylistRoute(P(1))),
            (weekend.Card.Subtitle, weekend.Card.Artwork, weekend.Card.Shape, weekend.Card.WatchStep, weekend.Card.Route));
        var lost = Assert.Single(vm.Tv);
        Assert.Equal(("12 episodes · 6h 10m\nShared by Ann", "/api/v2/playlists/x/image", true), (lost.Card.Subtitle, lost.Card.Artwork, lost.IsShared));
        Assert.Equal(CardShape.Square, Assert.Single(vm.Music).Card.Shape);
        Assert.True(Assert.Single(vm.YouTube).IsSmart);
    }

    [Fact]
    public async Task EveryPageIsRead()
    {
        var server = ListOf([.. Enumerable.Range(1, 250).Select(n => Playlist(n, $"List {n}"))]);
        var vm = new PlaylistsViewModel(server.SignIn(Adult()), new PlaylistsRoute());
        await vm.AppearAsync();
        Assert.Equal(250, vm.Movies.Count);
    }

    [Fact]
    public async Task OnlyAnAdultMakesPlaylists()
    {
        Assert.True(new PlaylistsViewModel(ListOf().SignIn(Adult()), new PlaylistsRoute()).CanCreate);
        Assert.False(new PlaylistsViewModel(ListOf().SignIn(Kid()), new PlaylistsRoute()).CanCreate);
        var vm = new PlaylistsViewModel(ListOf().SignIn(Kid()), new PlaylistsRoute());
        await vm.AppearAsync();
        Assert.Empty(vm.Movies);
    }

    [Fact]
    public async Task CreatingSendsTheTrimmedNameAndKindAndRereadsTheList()
    {
        var server = ListOf();
        server.Json("POST", Base, Playlist(9, "Friday"), 201);
        var vm = new PlaylistsViewModel(server.SignIn(Adult()), new PlaylistsRoute());
        await vm.AppearAsync();
        Assert.False(await vm.CreateAsync(PlaylistKind.Movies, "  "));
        Assert.Empty(server.Sent("POST", Base));
        server.Paged(Base, [Playlist(9, "Friday")]);
        Assert.True(await vm.CreateAsync(PlaylistKind.Tv, "  Friday "));
        var body = JsonDocument.Parse(Assert.Single(server.Sent("POST", Base)).Body!).RootElement;
        Assert.Equal(("Friday", "tv"), (body.GetProperty("name").GetString(), body.GetProperty("kind").GetString()));
        Assert.Equal("Friday", Assert.Single(vm.Movies).Card.Title);
    }

    [Fact]
    public async Task ARefusedCreateSaysWhy()
    {
        var server = ListOf();
        server.On("POST", Base, _ => FakeServer.Refusal(409, "duplicate", "You already have a playlist named that."));
        var vm = new PlaylistsViewModel(server.SignIn(Adult()), new PlaylistsRoute());
        await vm.AppearAsync();
        Assert.False(await vm.CreateAsync(PlaylistKind.Movies, "Weekend"));
        Assert.Equal("You already have a playlist named that.", vm.CreateError);
    }

    [Fact]
    public async Task APlaylistWatchOrPlaceChangeMovesATileButAStationEventDoesNot()
    {
        var server = ListOf(Playlist(1, "Weekend"));
        var signedIn = server.SignIn(Adult());
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());
        await vm.AppearAsync();
        int Reads() => server.Sent("GET", Base).Count;
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Station });
        Assert.Equal(1, Reads());
        foreach (var (kind, n) in new[] { (EventKind.Playlist, 2), (EventKind.Watch_state, 3), (EventKind.Progress, 4) })
        {
            signedIn.Live.Dispatch(new Event { Kind = kind, PlaylistId = P(1), ItemId = P(5) });
            await Until(() => Reads() == n);
        }
    }

    [Fact]
    public async Task OpeningATileGoesToItsPlaylist()
    {
        var server = ListOf(Playlist(1, "Weekend"));
        var signedIn = server.SignIn(Adult());
        var trail = new Trail(signedIn);
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());
        await vm.AppearAsync();
        vm.OpenCommand.Execute(vm.Movies[0]);
        Assert.Equal(new PlaylistRoute(P(1)), Assert.Single(trail.Routes));
    }

    [Fact]
    public async Task ATilesMenuReadsItsPlaylistAndItsDeleteLeavesThisScreenBe()
    {
        var server = ListOf(Playlist(7, "Weekend"))
            .Json("GET", $"{Base}/{{id}}", Playlist(7, "Weekend"))
            .Paged($"{Base}/{{id}}/entries", [Entry(1, "Alien")])
            .Paged($"{Base}/{{id}}/play-order", [Row(1, 1, "Alien")])
            .Json("GET", $"/profiles/{{id}}/favorites/{{id}}", $$"""{"itemId":"{{Id(7)}}","kind":"playlist"}""")
            .Json("DELETE", $"{Base}/{{id}}", "", 204);
        var signedIn = server.SignIn(Adult());
        var trail = new Trail(signedIn);
        var vm = new PlaylistsViewModel(signedIn, new PlaylistsRoute());
        await vm.AppearAsync();

        using var menu = await vm.ReadMenuAsync(Assert.Single(vm.Movies));
        Assert.Equal(("Weekend", "Unfavorite", true, new AddTarget(PlaylistKind.Movies, PlaylistId: P(7))), (menu.Name, menu.FavoriteLabel, menu.CanManage, menu.Adds));
        await menu.DeleteCommand.ExecuteAsync(null);
        Assert.Single(server.Sent("DELETE", $"{Base}/{{id}}"));
        Assert.Equal((null, 0), (menu.ActionError, trail.Backs));
    }
}
