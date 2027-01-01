using RabbitEars.Api.Models;
using RabbitEars.Core.Shell;

namespace RabbitEars.Core.Tests.Shell;

public class ShellViewModelTests
{
    private static Me Me() => new() { ActiveProfileId = Guid.NewGuid() };

    [Fact]
    public async Task OnlyTheKindsTheServerHasShowAfterHome()
    {
        var server = new FakeServer().Json("GET", "/libraries",
            """{"items":[{"id":"01a2c383-69be-79d3-b280-94f35c29f1c4","name":"Films","kind":"movies"},{"id":"01a2c383-69be-79d3-b280-94f35c29f1c5","name":"Songs","kind":"music"},{"id":"01a2c383-69be-79d3-b280-94f35c29f1c6","name":"Later","kind":"holograms"}]}""");
        var shell = new ShellViewModel(server.SignIn(Me()));
        await shell.AppearAsync();
        Assert.Equal(["Home", "Movies", "Music"], shell.Sections.Select(s => s.Title));
        Assert.Equal(new LibraryRoute(LibraryKind.Movies), shell.Sections[1].Route);
    }

    [Fact]
    public async Task TheTvTabsEndWithSearchAndTheDesktopSectionsDoNot()
    {
        var server = new FakeServer().Json("GET", "/libraries",
            """{"items":[{"id":"01a2c383-69be-79d3-b280-94f35c29f1c4","name":"Films","kind":"movies"}]}""");
        var shell = new ShellViewModel(server.SignIn(Me()));
        Assert.Equal(["Home", "TV", "Movies", "Music", "YouTube", "Search"], shell.Tabs.Select(s => s.Title));
        await shell.AppearAsync();
        Assert.Equal(["Home", "Movies", "Search"], shell.Tabs.Select(s => s.Title));
        Assert.Equal(new SearchRoute(), shell.Tabs[^1].Route);
        Assert.Equal(["Home", "Movies"], shell.Sections.Select(s => s.Title));
    }

    [Fact]
    public async Task EverySectionShowsWhileTheKindsAreUnknown()
    {
        var server = new FakeServer().On("GET", "/libraries", _ => FakeServer.Refusal(500, "internal"));
        var shell = new ShellViewModel(server.SignIn(Me()));
        await shell.AppearAsync();
        Assert.Equal(["Home", "TV", "Movies", "Music", "YouTube"], shell.Sections.Select(s => s.Title));
        Assert.NotNull(shell.Error);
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
        var shell = new ShellViewModel(Contract.Server(set).SignIn(Me()));
        await shell.AppearAsync();
        Assert.Null(shell.Error);
        Assert.Equal("Home", shell.Sections[0].Title);
        Assert.True(shell.Sections.Count > 1);
    }
}
