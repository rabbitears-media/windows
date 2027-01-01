using RabbitEars.Api.Models;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Settings;
using static RabbitEars.Core.Tests.Downloads.DownloadKit;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Downloads;

/// <summary>Settings' Downloads over the real store.</summary>
public class DownloadsViewModelTests
{
    [Fact]
    public async Task ListsEachRequestAndSetsHowTheProfileKeepsThem()
    {
        await using var kit = new DownloadKit();
        var movie = KeepTarget.Title(Movie, ItemKind.Movie, "Lantern");
        await kit.KeptAsync(movie, Movie);
        var page = new DownloadsViewModel(kit.SignedIn);
        await page.AppearAsync();

        var row = Assert.Single(page.Rows);
        Assert.Equal(("Lantern", "3 KB · 1080p · On this device", false), (row.Name, row.Detail, row.CanRetry));
        Assert.Equal("3 KB used", page.SpaceText);
        Assert.Equal(["Quality: Lmovies", "Quality: Ltv"], page.Qualities.Select(q => q.Title));
        Assert.Equal(["Original", "1080p", "720p", "480p", "360p"], page.Qualities[1].Labels);
        Assert.Equal("720p", page.Qualities[1].Labels[page.Qualities[1].Selected]);
        Assert.Equal(["Keep watched: Lmovies", "Keep watched: Ltv"], page.Keeps.Select(k => k.Title));

        page.Qualities[1].Selected = 3;
        page.Keeps[1].Keeps = false;
        page.PreferLocal = false;
        var settings = kit.Store.Settings(Admin);
        Assert.Equal((DownloadQuality.FourEightZerop, false, false), (settings.Quality(Tv, LibraryKind.Tv), settings.Keeps(Tv, LibraryKind.Tv), settings.PreferLocal));

        page.RemoveRowCommand.Execute(row);
        await Until(() => page.IsEmpty);
        Assert.Equal("0 bytes used", page.SpaceText);
    }
}
