using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Shell;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Browse;
using RabbitEars.Core.Tests.Sync;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.StationKit;

namespace RabbitEars.Core.Tests.Shell;

public class ShellViewModelTests
{
    private static Me Me() => new() { ActiveProfileId = Guid.NewGuid() };

    /// <summary>A library of kind in the replica, as a snapshot or a change brings it.</summary>
    private static Task AddLibrary(SignedIn signedIn, string kind)
    {
        var id = Guid.CreateVersion7();
        return R.Write(signedIn, db => db.Execute("INSERT INTO library (id, name, kind) VALUES (?1, ?2, ?2)", Sql.Bytes(id), kind), ("library", [id]));
    }

    [Fact]
    public async Task OnlyTheKindsTheReplicaHoldsShowAfterHomeAndTheServerIsNotAsked()
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(Me());
        await AddLibrary(signedIn, "music");
        await AddLibrary(signedIn, "holograms");
        var shell = new ShellViewModel(signedIn);
        await shell.AppearAsync();
        Assert.Equal(["Home", "TV", "Movies", "Music"], shell.Sections.Select(s => s.Title));
        Assert.Equal(new LibraryRoute(LibraryKind.Tv), shell.Sections[1].Route);
        Assert.Empty(server.Sent("GET", "/libraries"));
    }

    [Fact]
    public async Task TheTvTabsEndWithSearchAndTheDesktopSectionsDoNot()
    {
        var shell = new ShellViewModel(new FakeServer().SignIn(Me()));
        Assert.Equal(["Home", "TV", "Movies", "Music", "YouTube", "Search"], shell.Tabs.Select(s => s.Title));
        await shell.AppearAsync();
        Assert.Equal(["Home", "TV", "Movies", "Search"], shell.Tabs.Select(s => s.Title));
        Assert.Equal(new SearchRoute(), shell.Tabs[^1].Route);
        Assert.Equal(["Home", "TV", "Movies"], shell.Sections.Select(s => s.Title));
    }

    [Fact]
    public async Task EverySectionShowsBeforeTheFirstSnapshot()
    {
        var signedIn = new FakeServer().SignIn(Me());
        signedIn.Sync.Replica.Close();
        var shell = new ShellViewModel(signedIn);
        await shell.AppearAsync();
        Assert.Equal(["Home", "TV", "Movies", "Music", "YouTube"], shell.Sections.Select(s => s.Title));
        Assert.Null(shell.Error);
    }

    [Fact]
    public async Task ALibraryChangeReadsTheKindsAgain()
    {
        var signedIn = new FakeServer().SignIn(Me());
        var shell = new ShellViewModel(signedIn);
        await shell.AppearAsync();
        await AddLibrary(signedIn, "youtube");
        // The tabs are patched last, off this thread, so only their count is read meanwhile.
        await SyncKit.Until(() => shell.Tabs.Count == 5);
        Assert.Equal(["Home", "TV", "Movies", "YouTube"], shell.Sections.Select(s => s.Title));
    }

    [Fact]
    public void TheAccountMenuShowsTheProfileBrowsingAsItIsSaved()
    {
        var id = Guid.NewGuid();
        var signedIn = new FakeServer().SignIn(new Me { ActiveProfileId = id, Profiles = [new Account { Id = id, Name = "ada", Color = "#112233" }] });
        var shell = new ShellViewModel(signedIn);
        Assert.Equal(("ada", "A", "#112233"), (shell.Profile.Name, shell.Profile.Initial, shell.Profile.Color));
        signedIn.Me = new Me { ActiveProfileId = id, Profiles = [new Account { Id = id, Name = "Grace", AvatarUrl = "/avatars/g" }] };
        Assert.Equal(("Grace", "/avatars/g"), (shell.Profile.Name, shell.Profile.AvatarUrl));
        shell.Dispose();
        signedIn.Me = new Me { ActiveProfileId = id, Profiles = [new Account { Id = id, Name = "Later" }] };
        Assert.Equal("Grace", shell.Profile.Name);
    }

    [Fact]
    public void AMeWithoutTheProfileShowsNoName()
    {
        var shell = new ShellViewModel(new FakeServer().SignIn(Me()));
        Assert.Equal("", shell.Profile.Name);
    }

    [Theory]
    [MemberData(nameof(ContractReadTests.Sets), MemberType = typeof(ContractReadTests))]
    public async Task RecordedLibrariesRead(string set)
    {
        var shell = new ShellViewModel(Contract.Server(set).SignIn(Me(), set: set));
        await shell.AppearAsync();
        Assert.Null(shell.Error);
        Assert.Equal("Home", shell.Sections[0].Title);
        Assert.True(shell.Sections.Count > 1);
    }

    private static async Task<ShellViewModel> Listed(SignedIn signedIn)
    {
        var shell = new ShellViewModel(signedIn, lists: true);
        await shell.AppearAsync();
        return shell;
    }

    private static string[] Rows(ShellViewModel shell) => [.. shell.Sidebar.SkipWhile(o => o is ShellSection).Select(o => o switch
    {
        SidebarHeader h => $"# {h.Title}",
        SidebarList l => $"{l.Name}{(l.IsShared ? " shared" : "")}{(l.IsSmart ? " smart" : "")}",
        _ => "?",
    })];

    [Fact]
    public async Task AnAdultsSidebarListsEveryPlaylistByNameThenTheirOwnStationsEachUnderAHeading()
    {
        var signedIn = new FakeServer().SignIn(AdultMe());
        Guid road = default, marvel = default;
        await WriteAsync(signedIn, (db, changes) =>
        {
            var shared = SeedList(db, "weekend", "movies", SyncKit.Admin);
            SeedShare(db, shared, SyncKit.Kid, "read");
            road = SeedList(db, "Road", "music", SyncKit.Admin);
            SeedList(db, "Clips", "youtube", SyncKit.Admin, smart: true);
            SeedList(db, "Lost", "tv", SyncKit.Kid);
            SeedList(db, "Odd", "holograms", SyncKit.Admin);
            marvel = Station(db, changes, "Marvel");
            Station(db, changes, "Cozy", "tv", SyncKit.Kid, visibility: "household");
            Station(db, changes, "Lofi", "music");
            Station(db, changes, "Holo", "holograms");
        });

        var shell = await Listed(signedIn);

        Assert.Equal(["# Playlists", "Clips smart", "Road", "weekend shared", "# Stations", "Lofi", "Marvel"], Rows(shell));
        Assert.Equal(new PlaylistRoute(road), shell.Sidebar.OfType<SidebarList>().Single(l => l.Name == "Road").Route);
        Assert.Equal(new StationRoute(marvel), shell.Sidebar.OfType<SidebarList>().Single(l => l.Name == "Marvel").Route);
    }

    [Fact]
    public async Task TheSidebarListsStationsAfterTheLibrariesForAKidTooAndTheSectionsDoNot()
    {
        var shell = new ShellViewModel(new FakeServer().SignIn(KidMe()), lists: true);
        Assert.Equal(["Home", "TV", "Movies", "Music", "YouTube", "Stations"], shell.Sidebar.OfType<ShellSection>().Select(s => s.Title));
        await shell.AppearAsync();
        Assert.Equal(["Home", "TV", "Movies", "Stations"], shell.Sidebar.OfType<ShellSection>().Select(s => s.Title));
        Assert.Equal(new StationsRoute(), shell.Sidebar.OfType<ShellSection>().Last().Route);
        Assert.Equal(["Home", "TV", "Movies"], shell.Sections.Select(s => s.Title));
    }

    [Fact]
    public async Task AnAdultWithNoPlaylistsSeesTheHeadingAndNoStationsHeading()
    {
        var shell = await Listed(new FakeServer().SignIn(AdultMe()));
        Assert.Equal(["# Playlists"], Rows(shell));
    }

    [Fact]
    public async Task AKidSeesNoHeadingUntilAPlaylistIsListedForThemAndNeverStations()
    {
        var signedIn = new FakeServer().SignIn(KidMe());
        await WriteAsync(signedIn, (db, changes) =>
        {
            SeedList(db, "Adults", "movies", SyncKit.Admin);
            Station(db, changes, "Kid station", owner: SyncKit.Kid);
        });
        var shell = await Listed(signedIn);
        Assert.Empty(Rows(shell));

        await WriteAsync(signedIn, (db, changes) => changes.Add("playlist", new RowKey(SeedList(db, "Mine", "music", SyncKit.Kid))));

        await SyncKit.Until(() => Rows(shell).Length == 2);
        Assert.Equal(["# Playlists", "Mine"], Rows(shell));
    }

    [Fact]
    public async Task ASidebarListChangeReadsItAgainAndAPlainShellReadsNone()
    {
        var signedIn = new FakeServer().SignIn(AdultMe());
        var shell = await Listed(signedIn);
        var plain = new ShellViewModel(signedIn);
        await plain.AppearAsync();

        await WriteAsync(signedIn, (db, changes) =>
        {
            changes.Add("playlist", new RowKey(SeedList(db, "Road", "music", SyncKit.Admin)));
            Station(db, changes, "Marvel");
        });

        await SyncKit.Until(() => Rows(shell).Length == 4);
        Assert.Equal(["# Playlists", "Road", "# Stations", "Marvel"], Rows(shell));
        Assert.Equal(plain.Sections.Count, plain.Sidebar.Count);
    }

    [Fact]
    public async Task ASidebarPlaylistsMenuIsThePlaylistsOwnMoreAndItsDeleteReachesTheSidebar()
    {
        var signedIn = new FakeServer().SignIn(AdultMe());
        await WriteAsync(signedIn, (db, _) => SeedList(db, "Road", "music", SyncKit.Admin));
        var shell = await Listed(signedIn);

        using var menu = await shell.ReadMenuAsync(shell.Sidebar.OfType<SidebarList>().Single());
        Assert.Equal(("Road", true), (menu.Name, menu.CanManage));
        await menu.DeleteCommand.ExecuteAsync(null);

        await SyncKit.Until(() => Rows(shell).Length == 1);
        Assert.Equal(["# Playlists"], Rows(shell));
    }

    [Fact]
    public async Task ASelectedPlaylistOrStationThatVanishesFallsBackToHome()
    {
        var signedIn = new FakeServer().SignIn(AdultMe());
        Guid road = default, marvel = default;
        await WriteAsync(signedIn, (db, changes) =>
        {
            road = SeedList(db, "Road", "music", SyncKit.Admin);
            marvel = Station(db, changes, "Marvel");
        });
        var shell = await Listed(signedIn);
        Assert.Null(shell.Vanished(new PlaylistRoute(road)));
        Assert.Null(shell.Vanished(new StationRoute(marvel)));
        Assert.Null(shell.Vanished(new StationsRoute()));
        Assert.Null(shell.Vanished(new HomeRoute()));
        Assert.Null(shell.Vanished(null));

        await WriteAsync(signedIn, (db, changes) =>
        {
            db.Execute("DELETE FROM playlist WHERE id = ?1", road);
            changes.Add("playlist", new RowKey(road));
        });
        await SyncKit.Until(() => Rows(shell).Length == 3);

        Assert.Equal(new HomeRoute(), shell.Vanished(new PlaylistRoute(road)));
        Assert.Null(shell.Vanished(new StationRoute(marvel)));
    }
}
