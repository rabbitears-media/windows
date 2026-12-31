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
