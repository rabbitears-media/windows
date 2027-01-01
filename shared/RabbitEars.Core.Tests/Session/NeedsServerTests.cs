using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Live;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Tests.Browse;
using RabbitEars.Core.Tests.Music;
using RabbitEars.Core.Tests.Playback;
using RabbitEars.Core.Tests.Settings;
using RabbitEars.Core.Together;
using RabbitEars.Core.YouTube;

namespace RabbitEars.Core.Tests.Session;

/// <summary>What needs the server is off while a request has just found no server, and on again once one answers.</summary>
public class NeedsServerTests
{
    [Fact]
    public async Task OnlyARequestThatGetsNoAnswerMakesTheSignInOfflineAndOneThatIsAnsweredEndsIt()
    {
        var server = new FakeServer();
        var signedIn = B.SignIn(server);
        var heard = 0;
        using var follow = signedIn.OnReach(() => heard++);
        Assert.True(signedIn.Answered);

        await server.ReachAsync(signedIn, false);
        Assert.True(signedIn.Offline);
        Assert.False(signedIn.Answered);
        Assert.False(signedIn.Plays(B.Id(10)));

        await server.ReachAsync(signedIn, true);
        Assert.False(signedIn.Offline);
        Assert.True(signedIn.Answered);
        Assert.True(signedIn.Plays(B.Id(10)));
        Assert.Equal(2, heard);
    }

    [Fact]
    public void BeforeTheServerFirstAnswersNothingIsOffYetNothingIsAnswered()
    {
        var server = new FakeServer();
        var signedIn = B.SignIn(server);
        var connection = server.Connect();
        var fresh = new SignedIn
        {
            Server = connection,
            Sync = signedIn.Sync,
            Features = signedIn.Features,
            Me = signedIn.Me,
            Live = new LiveEvents(connection.Api),
            Navigator = new Navigator(),
            Store = new MemoryStore(),
        };

        Assert.Null(connection.Reached);
        Assert.False(fresh.Offline);
        Assert.False(fresh.Answered);
        Assert.True(fresh.Plays(B.Id(10)));
    }

    [Fact]
    public async Task DetailsPlayAndStartOverAreOffOfflineWhileTheQueuedWritesStayOn()
    {
        var server = new FakeServer();
        var signedIn = R.SignIn(server);
        await R.Write(signedIn, db =>
        {
            R.Clear(db);
            R.Movie(db, 10, "Lantern");
        });
        var routes = B.Navigated(signedIn);
        var vm = new ItemViewModel(signedIn, new ItemRoute(B.Id(10)));
        await vm.AppearAsync();
        Assert.True(vm.PlaysNow);

        await server.ReachAsync(signedIn, false);
        Assert.False(vm.PlaysNow);
        Assert.False(vm.PlayCommand.CanExecute(null));
        Assert.False(vm.StartOverCommand.CanExecute(null));
        Assert.True(vm.ToggleWatchedCommand.CanExecute(null));
        vm.PlayCommand.Execute(null);
        Assert.Empty(routes);

        await server.ReachAsync(signedIn, true);
        Assert.True(vm.PlaysNow);
        Assert.True(vm.PlayCommand.CanExecute(null));
        vm.PlayCommand.Execute(null);
        Assert.Equal(B.Id(10), Assert.IsType<PlayerRoute>(Assert.Single(routes)).Request.ItemId);
    }

    [Fact]
    public async Task ACollectionsPlayIsOffOffline()
    {
        var server = new FakeServer();
        var signedIn = R.SignIn(server);
        await R.Write(signedIn, db =>
        {
            R.Clear(db);
            R.Movie(db, 10, "One", 2001);
            R.Movie(db, 11, "Two", 2002);
            R.Collection(db, 600, "Saga", 10, 11);
        });
        var vm = new CollectionViewModel(signedIn, new CollectionRoute(B.Id(600)));
        await vm.AppearAsync();
        Assert.True(vm.PlayCommand.CanExecute(null));

        await server.ReachAsync(signedIn, false);
        Assert.False(vm.PlayCommand.CanExecute(null));

        await server.ReachAsync(signedIn, true);
        Assert.True(vm.PlayCommand.CanExecute(null));
    }

    [Fact]
    public async Task OfflineMusicDoesNotStartAndAnArtistsPopularIsNotAskedFor()
    {
        var rig = new MusicRig();
        await rig.SeedAsync();
        var album = new AlbumViewModel(rig.SignedIn, new AlbumRoute(MusicRig.Id(1)), rig.Player);
        var artist = new ArtistViewModel(rig.SignedIn, new ArtistRoute(MusicRig.Id(500)), rig.Player);
        await album.AppearAsync();
        await artist.AppearAsync();
        Assert.True(album.PlayCommand.CanExecute(null));
        Assert.True(artist.PlayCommand.CanExecute(null));

        await rig.Server.ReachAsync(rig.SignedIn, false);
        var asked = rig.Server.Sent("GET", "/music/songs").Count;
        Assert.False(album.PlayCommand.CanExecute(null));
        Assert.False(artist.PlayCommand.CanExecute(null));
        await album.PlaySongCommand.ExecuteAsync(album.Tracks[0]);
        Assert.Empty(rig.Started);
        await artist.ReloadAsync();
        Assert.Equal(asked, rig.Server.Sent("GET", "/music/songs").Count);
        Assert.Equal(5, artist.Popular.Count);

        await rig.Server.ReachAsync(rig.SignedIn, true);
        Assert.True(album.PlayCommand.CanExecute(null));
        await album.PlaySongCommand.ExecuteAsync(album.Tracks[0]);
        Assert.Single(rig.Started);
    }

    [Fact]
    public async Task AChannelsAndAVideosPlayAreOffOffline()
    {
        var rig = new MusicRig();
        await rig.SeedAsync();
        var channel = new ChannelViewModel(rig.SignedIn, new ChannelRoute(MusicRig.Id(601)));
        var video = new VideoViewModel(rig.SignedIn, MusicRig.Id(72));
        await channel.AppearAsync();
        await video.AppearAsync();
        Assert.True(channel.PlayCommand.CanExecute(null));
        Assert.True(video.PlayCommand.CanExecute(null));

        await rig.Server.ReachAsync(rig.SignedIn, false);
        Assert.False(channel.PlayCommand.CanExecute(null));
        Assert.False(video.PlaysNow);
        Assert.False(video.PlayCommand.CanExecute(null));
        video.PlayCommand.Execute(null);
        Assert.Empty(rig.Routes);

        await rig.Server.ReachAsync(rig.SignedIn, true);
        Assert.True(channel.PlayCommand.CanExecute(null));
        Assert.True(video.PlayCommand.CanExecute(null));
    }

    [Fact]
    public async Task APlaylistsPlayAndRulesAndAStationsRulesAreOffOffline()
    {
        var server = new FakeServer();
        var signedIn = B.SignIn(server);
        var playlist = new PlaylistViewModel(signedIn, new PlaylistRoute(B.Id(7)));
        var station = new StationViewModel(signedIn, new StationRoute(B.Id(8)));
        Assert.True(playlist.PlayCommand.CanExecute(null));
        Assert.True(playlist.Online);
        Assert.True(station.Online);

        await server.ReachAsync(signedIn, false);
        Assert.False(playlist.PlaysNow);
        Assert.False(playlist.PlayCommand.CanExecute(null));
        Assert.False(playlist.Online);
        Assert.False(station.Online);

        await server.ReachAsync(signedIn, true);
        Assert.True(playlist.PlayCommand.CanExecute(null));
        Assert.True(playlist.Online);
        Assert.True(station.Online);
    }

    [Fact]
    public async Task FriendsIsOffOfflineAndSaysItNeedsTheServer()
    {
        var server = new FakeServer();
        var signedIn = B.SignIn(server);
        var friends = new FriendsViewModel(signedIn);
        Assert.True(friends.Online);
        Assert.Null(friends.ServerNote);

        await server.ReachAsync(signedIn, false);
        Assert.False(friends.Online);
        Assert.Equal("Needs the server", friends.ServerNote);

        await server.ReachAsync(signedIn, true);
        Assert.True(friends.Online);
        Assert.Null(friends.ServerNote);
    }

    [Fact]
    public async Task RenamingTheHouseholdIsOffOfflineAndSaysItNeedsTheServer()
    {
        var (session, server, _) = await SettingsTests.Settings();
        var household = (HouseholdSettingsViewModel)Screens.Create(new HouseholdSettingsRoute(), session);
        household.NewName = "The Smiths";
        Assert.True(household.RenameCommand.CanExecute(null));
        Assert.Null(household.RenameNote);

        await server.ReachAsync(session.SignedIn!, false);
        Assert.False(household.RenameCommand.CanExecute(null));
        Assert.Equal("Needs the server", household.RenameNote);

        await server.ReachAsync(session.SignedIn!, true);
        Assert.True(household.RenameCommand.CanExecute(null));
        Assert.Null(household.RenameNote);

        // The rename that finds no server says so.
        server.Unreachable = true;
        await household.RenameCommand.ExecuteAsync(null);
        Assert.Equal("Can’t reach that server.", household.RenameError);
        Assert.False(household.RenameCommand.CanExecute(null));
    }

    [Fact]
    public async Task OfflineThePlayerAndTheWatchTogetherBannerAskNothing()
    {
        await UiThread.Enter();
        var server = new FakeServer();
        var signedIn = B.SignIn(server);
        await server.ReachAsync(signedIn, false);

        var player = new PlayerViewModel(signedIn, new PlayerRoute(new PlayRequest(B.Id(10))));
        player.Attach(new FakePlayer(), new DeviceFacts(ClientName.Windows, 1920, 1080));
        await player.AppearAsync();
        await new WatchTogetherBanner(signedIn).RefreshAsync();

        Assert.Empty(server.Sent("GET", "/playback/sessions"));
        Assert.Empty(server.Sent("GET", "/watch-together"));
    }
}
