using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Shell;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Browse;
using RabbitEars.Core.Tests.Sync;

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
}
