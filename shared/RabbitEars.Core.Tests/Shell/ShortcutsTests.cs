using RabbitEars.Api.Models;
using RabbitEars.Core.Shell;

namespace RabbitEars.Core.Tests.Shell;

public class ShortcutsTests
{
    [Fact]
    public void TheListNamesTheKeysTheWindowTakes()
    {
        var anywhere = Assert.Single(Shortcuts.Groups);
        Assert.Equal("Anywhere", anywhere.Title);
        Assert.Equal(
            [
                "Ctrl+F Search", "F5 or Ctrl+R Refresh", "Alt+Left Back", "Alt+Right Forward", "Ctrl+1 Home", "Ctrl+2 Movies",
                "Ctrl+3 TV", "Ctrl+4 Music", "Ctrl+5 YouTube", "Ctrl+6 Stations", "Ctrl+, Settings", "? or F1 Keyboard shortcuts",
            ],
            anywhere.Rows.Select(r => $"{r.Keys} {r.Does}"));
    }

    [Fact]
    public async Task ANumberShowsItsSectionOnlyWhenTheProfileHasIt()
    {
        var server = new FakeServer().Json("GET", "/libraries",
            """{"items":[{"id":"01a2c383-69be-79d3-b280-94f35c29f1c4","name":"Films","kind":"movies"}]}""");
        var shell = new ShellViewModel(server.SignIn(new Me { ActiveProfileId = Guid.NewGuid() }));
        await shell.AppearAsync();
        Assert.Equal(new HomeRoute(), shell.Numbered(1));
        Assert.Equal(new LibraryRoute(LibraryKind.Movies), shell.Numbered(2));
        Assert.Null(shell.Numbered(3));
        Assert.Null(shell.Numbered(5));
        Assert.Equal(new StationsRoute(), shell.Numbered(6));
        Assert.Null(shell.Numbered(0));
        Assert.Null(shell.Numbered(7));
    }
}
