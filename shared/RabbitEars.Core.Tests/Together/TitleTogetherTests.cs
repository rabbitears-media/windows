using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Session;
using RabbitEars.Core.Tests.Browse;
using RabbitEars.Core.Tests.Playback;
using RabbitEars.Core.Together;

namespace RabbitEars.Core.Tests.Together;

public class TitleTogetherTests
{
    private static string Page(params string[] items) => $$"""{"items":[{{string.Join(",", items)}}]}""";

    private static string Lobby(int version, string? members = null) => Room.State(version, status: "waiting", started: false, members: members ?? Room.Mine);

    private sealed record Setup(TitleTogether Together, FakeServer Server, SignedIn SignedIn, List<Route> Routes);

    private static async Task<Setup> Shown(FakeServer server)
    {
        var signedIn = server.SignIn(Room.Profile());
        var routes = new List<Route>();
        signedIn.Navigator.Requested += routes.Add;
        var together = new TitleTogether(signedIn, Guid.Parse(Room.Item));
        await together.AppearAsync();
        return new Setup(together, server, signedIn, routes);
    }

    [Fact]
    public async Task OneOnTheTitleThisDeviceIsNotInOffersJoinNamingItsEarliestMember()
    {
        var server = new FakeServer().Json("GET", "/watch-together", Page(Room.State(1, members: Room.HelgaMember + "," + Room.JasonMember)));
        var s = await Shown(server);
        Assert.Contains($"itemId={Room.Item}", server.Sent("GET", "/watch-together")[0].Query);
        Assert.Equal("Join Helga", s.Together.JoinLabel);
        Assert.False(s.Together.CanOpen);
        Assert.False(s.Together.InSync);
        Assert.Equal("Play", s.Together.PlayLabel("Play"));
    }

    [Fact]
    public async Task OpenOpensALobbyAndFollowsItWithHeldPolls()
    {
        var server = new FakeServer().Json("GET", "/watch-together", Page()).Json("POST", "/watch-together", Lobby(1), 201);
        var room = new SharedState(server, Lobby(1), 1);
        var s = await Shown(server);
        Assert.True(s.Together.CanOpen);
        Assert.Null(s.Together.JoinLabel);
        await s.Together.OpenCommand.ExecuteAsync(null);
        Assert.Equal(Room.Item, server.Sent("POST", "/watch-together")[0].Json.GetProperty("itemId").GetString());
        Assert.True(s.Together.InLobby);
        Assert.Equal("Watch Together · 1 here", s.Together.LobbyHeading);
        Assert.Equal("Watch Together", s.Together.SyncLabel);
        Assert.Equal("You", Assert.Single(s.Together.Members).Name);
        Assert.Equal("Play Together", s.Together.PlayLabel("Play"));
        await Wait.Until(() => server.Sent("GET", "/watch-together/{id}").Count == 1);
        Assert.Contains("afterVersion=1", server.Sent("GET", "/watch-together/{id}")[0].Query);
        Assert.Contains("waits=true", server.Sent("GET", "/watch-together/{id}")[0].Query);
        room.Set(Lobby(2, Room.Mine + "," + Room.HelgaMember), 2);
        await Wait.Until(() => s.Together.LobbyHeading == "Watch Together · 2 here");
        Assert.Equal("In sync with Helga", s.Together.SyncLabel);
        Assert.Equal(["You", "Helga"], s.Together.Members.Select(m => m.Name));
    }

    [Theory]
    [InlineData(false, 30_000L)]
    [InlineData(true, 45_000L)]
    public async Task AnotherMembersPlayOrAHoldTakesThisMemberIntoThePlayer(bool hold, long at)
    {
        var server = new FakeServer().Json("GET", "/watch-together", Page(Lobby(1, Room.Mine + "," + Room.HelgaMember)));
        var room = new SharedState(server, Lobby(1), 1);
        var s = await Shown(server);
        Assert.True(s.Together.InLobby);
        room.Set(hold
            ? Room.State(2, positionMs: 45_000, hold: Room.Hold(45_000, Room.HoldDevice(Room.Helga, "Helga", "ready")))
            : Room.State(2, playing: true, positionMs: 30_000), 2);
        await Wait.Until(() => s.Routes.Count == 1);
        var request = Assert.IsType<PlayerRoute>(s.Routes[0]).Request;
        Assert.Equal(Guid.Parse(Room.Item), request.ItemId);
        Assert.Equal(Guid.Parse(Room.Id), request.WatchTogetherId);
        Assert.Equal(at, request.PositionMs);
        // Into the player: hiding the details does not leave it.
        s.Together.Disappear();
        Assert.Empty(server.Sent("DELETE", "/watch-together/{id}"));
    }

    [Fact]
    public async Task PlayTogetherPlaysForEveryMemberAtTheSharedPosition()
    {
        var server = new FakeServer().Json("GET", "/watch-together", Page(Room.State(1, positionMs: 12_000)));
        _ = new SharedState(server, Room.State(1, positionMs: 12_000), 1);
        server.Json("PUT", "/watch-together/{id}/state", Room.State(2, playing: true, positionMs: 12_000, at: 500));
        var s = await Shown(server);
        Assert.False(s.Together.InLobby);
        Assert.Equal("In sync with Helga", s.Together.SyncLabel);
        await s.Together.PlayTogetherCommand.ExecuteAsync(null);
        var sent = Assert.Single(server.Sent("PUT", "/watch-together/{id}/state"));
        Assert.True(sent.Json.GetProperty("playing").GetBoolean());
        Assert.Equal(12_000, sent.Json.GetProperty("positionMs").GetInt64());
        Assert.Contains("waits=true", sent.Query);
        Assert.IsType<PlayerRoute>(Assert.Single(s.Routes));
    }

    [Fact]
    public async Task JoiningOneThatEndedSaysWhyAndJoinsNothing()
    {
        var server = new FakeServer().Json("GET", "/watch-together", Page(Room.State(1, members: Room.HelgaMember)))
            .On("POST", "/watch-together/{id}/join", _ => FakeServer.Refusal(409, "conflict", "This Watch Together has ended."));
        var s = await Shown(server);
        await s.Together.JoinCommand.ExecuteAsync(null);
        Assert.Contains("waits=true", server.Sent("POST", "/watch-together/{id}/join")[0].Query);
        Assert.Equal("This Watch Together has ended.", s.Together.Error);
        Assert.False(s.Together.InSync);
        Assert.Equal("Join Helga", s.Together.JoinLabel);
    }

    [Fact]
    public async Task HiddenInTheLobbyThisDeviceLeavesIt()
    {
        var server = new FakeServer().Json("GET", "/watch-together", Page(Lobby(1)));
        _ = new SharedState(server, Lobby(1), 1);
        var s = await Shown(server);
        s.Together.Disappear();
        await Wait.Until(() => server.Sent("DELETE", "/watch-together/{id}").Count == 1);
        Assert.Contains("scope=self", server.Sent("DELETE", "/watch-together/{id}")[0].Query);
        Assert.False(s.Together.InSync);
    }

    [Fact]
    public async Task LeaveLeavesAndOffersWhatIsStillOpen()
    {
        var server = new FakeServer().Json("GET", "/watch-together", Page(Room.State(1)));
        _ = new SharedState(server, Room.State(1), 1);
        var s = await Shown(server);
        server.Json("GET", "/watch-together", Page(Room.State(2, members: Room.HelgaMember)));
        await s.Together.LeaveCommand.ExecuteAsync(null);
        Assert.Contains("scope=self", Assert.Single(server.Sent("DELETE", "/watch-together/{id}")).Query);
        Assert.False(s.Together.InSync);
        Assert.Equal("Join Helga", s.Together.JoinLabel);
    }

    [Fact]
    public async Task AWatchTogetherEventAsksAgainWhileThisDeviceIsInNone()
    {
        var server = new FakeServer().Json("GET", "/watch-together", Page());
        var s = await Shown(server);
        server.Json("GET", "/watch-together", Page(Room.State(1, members: Room.HelgaMember)));
        s.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_together, Change = "opened", WatchTogetherId = Guid.Parse(Room.Id) });
        await Wait.Until(() => s.Together.JoinLabel == "Join Helga");
        s.Together.Disappear();
        s.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_together, Change = "ended" });
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(2, server.Sent("GET", "/watch-together").Count);
    }

    [Fact]
    public async Task ANewTargetLeavesTheLobbyOnTheOldOneAndAsksAfterTheNew()
    {
        var server = new FakeServer().Json("GET", "/watch-together", Page(Lobby(1)));
        _ = new SharedState(server, Lobby(1), 1);
        var s = await Shown(server);
        Assert.True(s.Together.InLobby);
        server.Json("GET", "/watch-together", Page());
        var other = Guid.Parse("01a2cbfa-0000-7000-8000-0000000000d7");
        s.Together.Target(other);
        Assert.False(s.Together.InSync);
        Assert.Equal(other, s.Together.ItemId);
        await Wait.Until(() => server.Sent("DELETE", "/watch-together/{id}").Count == 1);
        await Wait.Until(() => server.Sent("GET", "/watch-together").Count == 2);
        Assert.Contains($"itemId={other}", server.Sent("GET", "/watch-together")[1].Query);
        Assert.True(s.Together.CanOpen);
    }

    [Fact]
    public async Task WithoutATargetNothingIsAskedOrOffered()
    {
        var server = new FakeServer().Json("GET", "/watch-together", Page());
        using var together = new TitleTogether(server.SignIn(Room.Profile()), null);
        await together.AppearAsync();
        await together.OpenCommand.ExecuteAsync(null);
        Assert.False(together.CanOpen);
        Assert.Empty(server.Sent("GET", "/watch-together"));
        Assert.Empty(server.Sent("POST", "/watch-together"));
    }

    [Fact]
    public async Task APlayCarriesTheAudioPickTheDetailsGiveForTheTitle()
    {
        var track = Guid.NewGuid();
        var server = new FakeServer().Json("GET", "/watch-together", Page(Lobby(1, Room.Mine + "," + Room.HelgaMember)));
        var room = new SharedState(server, Lobby(1), 1);
        var signedIn = server.SignIn(Room.Profile());
        var routes = new List<Route>();
        signedIn.Navigator.Requested += routes.Add;
        using var together = new TitleTogether(signedIn, Guid.Parse(Room.Item), item => item == Guid.Parse(Room.Item) ? track : null);
        await together.AppearAsync();
        room.Set(Room.State(2, playing: true, positionMs: 30_000), 2);
        await Wait.Until(() => routes.Count == 1);
        Assert.Equal(track, Assert.IsType<PlayerRoute>(routes[0]).Request.AudioTrackId);
    }

    [Fact]
    public async Task OnASeasonsPageItIsOnTheEpisodePlayPlaysOnceThePageKnowsIt()
    {
        var server = new FakeServer().Json("GET", $"/items/{B.Id(21)}", B.Season(21, 20, 1)).Json("GET", $"/items/{B.Id(20)}", B.Show(20, "Alpha"))
            .Json("GET", "/items", B.Page([B.Episode(41, 21, 20, 1, "One"), B.Episode(42, 21, 20, 2, "Two")]))
            .Json("GET", "/profiles/{id}/watch-state", B.Page([B.State(41, watched: true, lastPlayed: "2026-03-01T00:00:00Z")]))
            .Json("GET", "/watch-together", Page());
        var signedIn = B.SignIn(server);
        var details = new ItemViewModel(signedIn, new ItemRoute(B.Id(21)));
        using var together = TitleTogether.For(signedIn, details);
        await together.AppearAsync();
        Assert.Null(together.ItemId);
        Assert.False(together.CanOpen);
        await details.AppearAsync();
        Assert.Equal(B.Id(42), together.ItemId);
        await Wait.Until(() => server.Sent("GET", "/watch-together").Count == 1);
        Assert.Contains($"itemId={B.Id(42)}", server.Sent("GET", "/watch-together")[0].Query);
        Assert.True(together.CanOpen);
    }

    [Fact]
    public async Task OnACollectionsPageItIsOnTheMoviePlayPlaysAndFollowsItAsThePlaceMoves()
    {
        var progress = $$"""{"collectionId":"{{B.Id(600)}}","status":"next","index":1,"count":2,"itemId":"{{B.Id(11)}}"}""";
        var server = new FakeServer()
            .Json("GET", "/profiles/{id}/watch-state", B.Page([]))
            .Json("GET", $"/collections/{B.Id(600)}", $$"""{"id":"{{B.Id(600)}}","name":"Saga","movieCount":2}""")
            .Json("GET", $"/collections/{B.Id(600)}/movies", B.Page([B.Movie(10, "One"), B.Movie(11, "Two")]))
            .Json("GET", $"/items/{B.Id(11)}", B.Movie(11, "Two"))
            .Json("GET", "/watch-together", Page());
        var signedIn = B.SignIn(server);
        var collection = new CollectionViewModel(signedIn, new CollectionRoute(B.Id(600)));
        using var together = TitleTogether.For(signedIn, collection, () => collection.PlayItemId);
        await together.AppearAsync();
        Assert.Null(together.ItemId);
        Assert.False(together.CanOpen);
        await collection.AppearAsync();
        Assert.Equal(B.Id(10), together.ItemId);
        await Wait.Until(() => server.Sent("GET", "/watch-together").Count == 1);
        Assert.Contains($"itemId={B.Id(10)}", server.Sent("GET", "/watch-together")[0].Query);

        server.Json("GET", $"/profiles/{{id}}/collections/{B.Id(600)}/progress", progress);
        await collection.ReloadAsync();
        Assert.Equal(B.Id(11), together.ItemId);
        await Wait.Until(() => server.Sent("GET", "/watch-together").Count == 2);
        Assert.Contains($"itemId={B.Id(11)}", server.Sent("GET", "/watch-together")[1].Query);

        // Gone with the page: a later change of the collection's place moves it no more.
        together.Dispose();
        server.Json("GET", $"/profiles/{{id}}/collections/{B.Id(600)}/progress", progress.Replace("\"next\"", "\"complete\""));
        await collection.ReloadAsync();
        Assert.Equal(B.Id(10), collection.PlayItemId);
        Assert.Equal(B.Id(11), together.ItemId);
    }

    [Fact]
    public async Task OneThatIsGoneIsNoLongerShown()
    {
        var server = new FakeServer().Json("GET", "/watch-together", Page(Lobby(1)))
            .On("GET", "/watch-together/{id}", _ => FakeServer.Refusal(404, "not_found"));
        var s = await Shown(server);
        server.Json("GET", "/watch-together", Page());
        await Wait.Until(() => !s.Together.InSync);
        Assert.True(s.Together.CanOpen);
        Assert.Empty(s.Routes);
    }
}
