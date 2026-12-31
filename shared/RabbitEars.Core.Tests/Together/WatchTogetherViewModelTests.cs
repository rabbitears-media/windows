using RabbitEars.Api.Models;
using RabbitEars.Core.Tests.Playback;
using RabbitEars.Core.Together;

namespace RabbitEars.Core.Tests.Together;

public class WatchTogetherViewModelTests
{
    private const string Other = "01a2cbfa-0000-7000-8000-0000000000a2";
    private const string Video = "01a2cbfa-0000-7000-8000-0000000000d1";

    /// <summary>Another Watch together, on a YouTube video, that Helga and Jason are in.</summary>
    private static string OnVideo(string more = "") => Room.State(3, playing: true, members: Room.HelgaMember + "," + Room.JasonMember, more: more)
        .Replace(Room.Id, Other).Replace(Room.Item, Video).Replace("\"movie\"", "\"video\"").Replace("Dune", "Lo-fi Beats");

    [Fact]
    public async Task ItListsEveryOpenOnePageByPageWithWhoIsInItAndHowItStands()
    {
        var paused = $$""","pausedById":"{{Room.Helga}}","pausedByName":"Helga" """;
        var server = new FakeServer()
            .On("GET", "/watch-together", s => FakeServer.Answer(200, s.Query.Contains("offset=50")
                ? $$"""{"items":[{{OnVideo(paused).Replace("\"playing\":true", "\"playing\":false")}}]}"""
                : $$"""{"items":[{{Room.State(1, status: "waiting", started: false)}},{{Room.State(9, status: "ended").Replace(Room.Id, "01a2cbfa-0000-7000-8000-0000000000a9")}},{{Room.State(2).Replace("\"movie\"", "\"concert\"")}}],"nextOffset":50}"""));
        _ = new SharedState(server, Room.State(1, status: "waiting", started: false), 1);
        var vm = new WatchTogetherViewModel(server.SignIn(Room.Profile()), new WatchTogetherRoute());
        await vm.AppearAsync();
        Assert.Null(vm.Error);
        Assert.Equal(
        [
            new TogetherRow(Guid.Parse(Room.Id), Guid.Parse(Room.Item), "Dune", "You and Helga", "Watch Together · 2 here", true, null, new ItemRoute(Guid.Parse(Room.Item))),
            new TogetherRow(Guid.Parse(Other), Guid.Parse(Video), "Lo-fi Beats", "Helga and Jason", "Helga paused", false, "Join Helga", new VideoRoute(Guid.Parse(Video))),
        ], vm.Sessions);
        Assert.False(vm.IsEmpty);
        Assert.Equal(Guid.Parse(Room.Item), vm.Mine?.ItemId);
        await Wait.Until(() => vm.Mine?.InLobby == true);
        Assert.Equal("Watch Together · 2 here", vm.Mine?.LobbyHeading);
    }

    [Fact]
    public async Task JoinJoinsOnThisDeviceAndShowsItsLobby()
    {
        var server = new FakeServer().Json("GET", "/watch-together", $$"""{"items":[{{OnVideo().Replace("\"playing\":true", "\"playing\":false")}}]}""");
        var joined = OnVideo().Replace("\"playing\":true", "\"playing\":false").Replace(Room.HelgaMember + "," + Room.JasonMember, Room.HelgaMember + "," + Room.JasonMember + "," + Room.Mine);
        server.Json("POST", "/watch-together/{id}/join", joined);
        _ = new SharedState(server, joined, 3);
        var vm = new WatchTogetherViewModel(server.SignIn(Room.Profile()), new WatchTogetherRoute());
        await vm.AppearAsync();
        Assert.Null(vm.Mine);
        server.Json("GET", "/watch-together", $$"""{"items":[{{joined}}]}""");
        await vm.JoinCommand.ExecuteAsync(vm.Sessions[0]);
        var sent = Assert.Single(server.Sent("POST", "/watch-together/{id}/join"));
        Assert.Equal($"/watch-together/{Other}/join", sent.Path);
        Assert.Contains("waits=true", sent.Query);
        Assert.Equal(Guid.Parse(Video), vm.Mine?.ItemId);
        Assert.Equal("In sync with Helga and Jason", vm.Mine?.SyncLabel);
    }

    [Fact]
    public async Task OpenGoesToTheTitlesDetailsAndNothingOpenSaysSo()
    {
        var server = new FakeServer().Json("GET", "/watch-together", $$"""{"items":[{{OnVideo()}}]}""");
        var signedIn = server.SignIn(Room.Profile());
        var routes = new List<Route>();
        signedIn.Navigator.Requested += routes.Add;
        var vm = Assert.IsType<WatchTogetherViewModel>(Screens.Create(new WatchTogetherRoute(), signedIn));
        await vm.AppearAsync();
        vm.OpenCommand.Execute(vm.Sessions[0]);
        Assert.Equal([new VideoRoute(Guid.Parse(Video))], routes);
        server.Json("GET", "/watch-together", """{"items":[]}""");
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_together, Change = "ended", WatchTogetherId = Guid.Parse(Other) });
        await Wait.Until(() => vm.IsEmpty);
        Assert.Empty(vm.Sessions);
    }

    [Fact]
    public async Task HiddenItLeavesTheLobbyItIsIn()
    {
        var server = new FakeServer().Json("GET", "/watch-together", $$"""{"items":[{{Room.State(1, status: "waiting", started: false)}}]}""");
        _ = new SharedState(server, Room.State(1, status: "waiting", started: false), 1);
        var vm = new WatchTogetherViewModel(server.SignIn(Room.Profile()), new WatchTogetherRoute());
        await vm.AppearAsync();
        await Wait.Until(() => vm.Mine?.InLobby == true);
        vm.Disappear();
        await Wait.Until(() => server.Sent("DELETE", "/watch-together/{id}").Count == 1);
        Assert.Contains("scope=self", server.Sent("DELETE", "/watch-together/{id}")[0].Query);
    }

    [Fact]
    public async Task TheBannerOffersTheNewestOneThisDeviceIsNotInUntilDismissed()
    {
        var server = new FakeServer().Json("GET", "/watch-together",
            $$"""{"items":[{{Room.State(1)}},{{OnVideo()}},{{Room.State(4, status: "joined", members: Room.HelgaMember).Replace(Room.Id, "01a2cbfa-0000-7000-8000-0000000000a3").Replace("Dune", "Arrival")}}]}""");
        var signedIn = server.SignIn(Room.Profile());
        var banner = new WatchTogetherBanner(signedIn);
        await banner.RefreshAsync();
        Assert.Equal("Helga and Jason are in a Watch Together for Lo-fi Beats.", banner.Text);
        Assert.Equal(["Helga", "Jason"], banner.Faces.Select(f => f.Name));
        banner.DismissCommand.Execute(null);
        Assert.Equal("Helga is in a Watch Together for Arrival.", banner.Text);
        banner.DismissCommand.Execute(null);
        Assert.Null(banner.Text);
        Assert.Empty(banner.Faces);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheBannersJoinOpensTheTitlesDetailsOrSaysWhyNot(bool video)
    {
        string Shown(string json) => video ? json : json.Replace("\"video\"", "\"movie\"");
        var server = new FakeServer().Json("GET", "/watch-together", $$"""{"items":[{{Shown(OnVideo())}}]}""")
            .On("POST", "/watch-together/{id}/join", _ => FakeServer.Refusal(409, "conflict", "This Watch Together has ended."));
        var signedIn = server.SignIn(Room.Profile());
        var routes = new List<Route>();
        signedIn.Navigator.Requested += routes.Add;
        var banner = new WatchTogetherBanner(signedIn);
        await banner.RefreshAsync();
        await banner.JoinCommand.ExecuteAsync(null);
        Assert.Equal("This Watch Together has ended.", banner.Error);
        Assert.Empty(routes);
        server.Json("POST", "/watch-together/{id}/join", Shown(OnVideo().Replace(Room.JasonMember, Room.JasonMember + "," + Room.Mine)));
        await banner.JoinCommand.ExecuteAsync(null);
        Assert.Contains("waits=true", server.Sent("POST", "/watch-together/{id}/join")[1].Query);
        Assert.Null(banner.Error);
        Assert.Equal([video ? new VideoRoute(Guid.Parse(Video)) : new ItemRoute(Guid.Parse(Video))], routes);
        Assert.Null(banner.Text);
    }
}
