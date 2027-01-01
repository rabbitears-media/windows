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
    public void TheProfileButtonFollowsTheProfileBrowsing()
    {
        var id = Guid.Parse("01a2cbfa-61b6-774f-9e0a-6dc75db45d6d");
        var me = new Me { ActiveProfileId = id, Profiles = [new Account { Id = id, Name = "ada", Color = "#2E6B5B" }] };
        var signedIn = new FakeServer().SignIn(me);
        var shell = new ShellViewModel(signedIn);
        Assert.Equal(new ProfileBadge("ada", "A", "#2E6B5B", null, "Profile: ada"), shell.Profile);
        signedIn.Me = new Me { ActiveProfileId = id, Profiles = [new Account { Id = id, Name = "Bea", Color = "#2E6B5B", AvatarUrl = "/api/v2/avatars/1" }] };
        Assert.Equal(new ProfileBadge("Bea", "B", "#2E6B5B", "/api/v2/avatars/1", "Profile: Bea"), shell.Profile);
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
