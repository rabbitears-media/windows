using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Downloads;
using static RabbitEars.Core.Tests.Downloads.DownloadKit;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Downloads;

/// <summary>The Downloaded filter of the library grids, one switch for every one.</summary>
public class DownloadedFilterTests
{
    internal static async Task OfflineAsync(DownloadKit kit)
    {
        kit.Server.OnAsync("GET", "/me", _ => throw new HttpRequestException("unreachable"));
        await Assert.ThrowsAsync<HttpRequestException>(() => kit.SignedIn.Api.Me.GetAsync());
        await Until(() => kit.SignedIn.Offline);
    }

    [Fact]
    public async Task TheDownloadedFilterKeepsWhatPlaysFromTheDeviceAndSaysSoWhenNothingDoes()
    {
        await using var kit = new DownloadKit();
        await kit.KeptAsync(KeepTarget.Title(Second, ItemKind.Episode, "Second"), Second);
        var movies = new LibraryViewModel(kit.SignedIn, new LibraryRoute(LibraryKind.Movies));
        var shows = new LibraryViewModel(kit.SignedIn, new LibraryRoute(LibraryKind.Tv));
        await movies.AppearAsync();
        await shows.AppearAsync();
        await Until(() => movies.Items.Count > 0 && shows.Items.Count > 0);
        Assert.True(movies.OffersDownloaded);
        Assert.Equal("No movies match.", movies.EmptyText);

        shows.DownloadedOnly = true;

        // One switch for every grid.
        Assert.True(movies.DownloadedOnly);
        await Until(() => movies.Items.Count == 0);
        Assert.Equal("Nothing downloaded here yet.", movies.EmptyText);
        Assert.Equal(1, movies.FilterCount);
        await Until(() => shows.Items.Count == 1);
        Assert.Equal(Show.ToString(), shows.Items[0].Key);

        movies.ClearFiltersCommand.Execute(null);
        Assert.False(shows.DownloadedOnly);
        await Until(() => movies.Items.Count > 0);
    }

    [Fact]
    public async Task GoingOfflineSwitchesTheFilterOn()
    {
        await using var kit = new DownloadKit();
        await kit.KeptAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern"), Movie);
        var shows = new LibraryViewModel(kit.SignedIn, new LibraryRoute(LibraryKind.Tv));
        await shows.AppearAsync();
        await Until(() => shows.Items.Count > 0);

        await OfflineAsync(kit);

        await Until(() => shows.DownloadedOnly && shows.Items.Count == 0);
        Assert.Equal("Nothing downloaded here yet.", shows.EmptyText);
    }
}
