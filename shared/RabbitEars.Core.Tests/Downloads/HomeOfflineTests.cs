using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Downloads;
using static RabbitEars.Core.Tests.Downloads.DownloadedFilterTests;
using static RabbitEars.Core.Tests.Downloads.DownloadKit;

namespace RabbitEars.Core.Tests.Downloads;

/// <summary>Home's Play while the server is not reached.</summary>
public class HomeOfflineTests
{
    [Fact]
    public async Task OfflinePlayOnAHomeTileOfATitleNotOnTheDeviceOpensItsDetails()
    {
        await using var kit = new DownloadKit();
        await kit.KeptAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern"), Movie);
        var home = new HomeViewModel(kit.SignedIn, new HomeRoute());
        var went = new List<Route>();
        kit.SignedIn.Navigator.Requested += went.Add;
        Card Tile(Guid id) => new(id.ToString(), "Tile", null, null, CardShape.Landscape, 0, new ItemRoute(id));

        home.PlayCommand.Execute(Tile(Second));
        await OfflineAsync(kit);
        home.PlayCommand.Execute(Tile(Second));
        home.PlayCommand.Execute(Tile(Movie));

        Assert.Equal([new PlayerRoute(new PlayRequest(Second)), new ItemRoute(Second), new PlayerRoute(new PlayRequest(Movie))], went);
    }
}
