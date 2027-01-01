using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Session;
using static RabbitEars.Core.Tests.Downloads.DownloadedFilterTests;
using static RabbitEars.Core.Tests.Downloads.DownloadKit;

namespace RabbitEars.Core.Tests.Downloads;

/// <summary>A tile's or page's menu where the app downloads: its Download row.</summary>
public class DownloadMenuTests
{
    private static MenuEntry? Download(ItemMenu? menu) => menu?.Sections.SelectMany(s => s).FirstOrDefault(e => e.Action == MenuAction.Download);

    [Fact]
    public async Task DownloadFollowsWatchTogetherReadsRemoveOnceAskedAndOnlyDownloadNeedsTheServer()
    {
        await using var kit = new DownloadKit();
        kit.Store.Attach(kit.SignedIn);

        var movie = await ItemMenu.ReadAsync(kit.SignedIn, new ItemRoute(Movie), tile: false, watchTogether: true);
        Assert.Equal([["Start over", "Dismiss", "Watch Together", "Download"], ["Add to playlist", "Add to station"]], movie!.Sections.Take(2).Select(s => s.Select(e => e.Title).ToArray()).ToArray());
        Assert.Equal(KeepTarget.Title(Movie, ItemKind.Movie, ""), movie.Keeps);
        var second = await ItemMenu.ReadAsync(kit.SignedIn, new ItemRoute(Second));

        await kit.KeptAsync(movie.Keeps, Movie);
        var kept = Download(await ItemMenu.ReadAsync(kit.SignedIn, new ItemRoute(Movie)))!;
        Assert.Equal("Remove download", kept.Title);

        await OfflineAsync(kit);
        Assert.False(movie.NeedsServer(kept));
        Assert.True(second!.NeedsServer(Download(second)!));
        Assert.Equal(SignedIn.NeedsServer, await second.RunAsync(Download(second)!));
    }

    [Fact]
    public async Task WhereNothingDownloadsThereIsNoDownloadRow()
    {
        await using var kit = new DownloadKit();
        var without = new SignedIn
        {
            Server = kit.SignedIn.Server,
            Sync = kit.SignedIn.Sync,
            Features = kit.SignedIn.Features,
            Me = DownloadKit.Me,
            Live = kit.SignedIn.Live,
            Navigator = new Navigator(),
            Store = new MemoryStore(),
        };

        Assert.NotNull(Download(await ItemMenu.ReadAsync(kit.SignedIn, new ItemRoute(Movie))));
        Assert.Null(Download(await ItemMenu.ReadAsync(without, new ItemRoute(Movie))));
    }
}
