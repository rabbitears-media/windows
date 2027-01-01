using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Downloads;
using static RabbitEars.Core.Tests.Downloads.DownloadedFilterTests;
using static RabbitEars.Core.Tests.Downloads.DownloadKit;

namespace RabbitEars.Core.Tests.Downloads;

/// <summary>Shuffle while the server is not reached.</summary>
public class OfflineShuffleTests
{
    [Fact]
    public async Task OfflineShufflePlaysOnlyTheEpisodesOnTheDevice()
    {
        await using var kit = new DownloadKit();
        await kit.KeptAsync(KeepTarget.Title(Second, ItemKind.Episode, "Second"), Second);
        var went = new List<Route>();
        kit.SignedIn.Navigator.Requested += went.Add;
        var season = new ItemViewModel(kit.SignedIn, new ItemRoute(Season));
        await season.AppearAsync();
        await season.ShuffleCommand.ExecuteAsync(null);
        Assert.Contains(Pilot, Played(went[^1]));

        await OfflineAsync(kit);
        await season.ShuffleCommand.ExecuteAsync(null);

        Assert.Equal([Second], Played(went[^1]));
    }

    private static List<Guid> Played(Route route)
    {
        var request = Assert.IsType<PlayerRoute>(route).Request;
        return [request.ItemId, .. request.Queue ?? []];
    }
}
