using System.Net;
using RabbitEars.Api.Models;
using RabbitEars.Core.Artwork;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Server;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using RabbitEars.Core.Tests.Sync;
using static RabbitEars.Core.Tests.Downloads.DownloadKit;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Downloads;

/// <summary>The download store through the real client: requests, their titles' files, and what is kept across launches.</summary>
public class DownloadStoreTests
{
    [Fact]
    public async Task AKeptMovieIsResolvedClaimedFetchedAndReleased()
    {
        await using var kit = new DownloadKit();

        var title = await kit.KeptAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern", LanternEdition), Movie);

        Assert.Equal(kit.Catalog[Movie].File, File.ReadAllBytes(kit.Store.FileOf(title.File!)));
        Assert.Equal((Movie, LanternEdition, DownloadQuality.OneZeroEightZerop, 3000L), (title.MediaFileId, title.EditionId, title.Quality, title.SizeBytes));
        var resolve = Assert.Single(kit.Server.Sent("POST", $"/profiles/{Admin}/downloads/resolve")).Json.GetProperty("titles")[0];
        Assert.Equal(("1080p", LanternEdition), (resolve.GetProperty("quality").GetString(), resolve.GetProperty("editionId").GetGuid()));
        Assert.Single(kit.Server.Sent("POST", $"/profiles/{Admin}/downloads/batch"));
        await Until(() => kit.Server.Sent("DELETE", $"/profiles/{Admin}/downloads/{{id}}").Count == 1);
        await Until(() => kit.Store.Titles[Movie].Claim is null);
        Assert.Contains(Movie, kit.Store.Playable(Admin));
        Assert.Equal(3000, kit.Store.UsedBytes);
        var request = Assert.Single(kit.Store.Requests(Admin));
        Assert.Equal("On this device", kit.Store.StateText(request));

        // The next launch reads what this one kept.
        await kit.Store.DetachAsync();
        var again = new DownloadStore(kit.Folder);
        Assert.Equal(TitleState.OnDevice, again.OnDevice(Movie, Admin)?.State);
        Assert.Equal(request.Target, Assert.Single(again.Requests(Admin)).Target);
    }

    [Fact]
    public async Task AShowStandsForItsEpisodesLessTheWatchedWhereItsLibraryLetsThemGo()
    {
        await using var kit = new DownloadKit();
        kit.Store.Attach(kit.SignedIn);
        var show = KeepTarget.Title(Show, ItemKind.Show, "Alpha");

        Assert.Equal([Pilot, Second], (await kit.PlanAsync(show)).Titles.Select(t => t.ItemId!.Value));
        kit.Store.SetSettings(Admin, new DownloadSettings { Keep = new Dictionary<Guid, bool> { [Tv] = false } });
        var plan = await kit.PlanAsync(show);
        Assert.Equal([Second], plan.Titles.Select(t => t.ItemId!.Value));
        Assert.Equal(DownloadQuality.SevenTwoZerop, plan.Quality);
        // A single episode asked for is kept watched or not.
        Assert.Equal([Pilot], (await kit.PlanAsync(KeepTarget.Title(Pilot, ItemKind.Episode, "Pilot"))).Titles.Select(t => t.ItemId!.Value));

        kit.Store.Keep(plan);
        await Until(() => kit.Store.OnDevice(Second, Admin) is not null);
        Assert.Equal(new HashSet<Guid> { Season, Show }, kit.Store.OnDevice(Second, Admin)!.Above.ToHashSet());
        Assert.Equal(new HashSet<Guid> { Second, Season, Show }, kit.Store.Playable(Admin));
    }

    [Fact]
    public async Task TheDownloadedMarkNamesATitlesSizeAndAContainerAskedForOnceAllOfItIsHere()
    {
        await using var kit = new DownloadKit();
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        kit.Serve = async (item, _, file) =>
        {
            if (item == Second) await second.Task;
            return Whole(file);
        };
        kit.Store.Attach(kit.SignedIn);
        kit.Store.Keep(await kit.PlanAsync(KeepTarget.Title(Show, ItemKind.Show, "Alpha")));

        await Until(() => kit.Store.OnDevice(Pilot, Admin) is not null);
        var early = (kit.Store.Mark(Pilot), kit.Store.Mark(Second), kit.Store.Mark(Show));
        // Let go first: the kit's detach waits for the held transfer.
        second.SetResult();
        Assert.Equal(("Downloaded (720p)", null, null), early);
        await Until(() => kit.Store.OnDevice(Second, Admin) is not null);
        // The season holds both but was not asked for itself.
        Assert.Equal(("Downloaded", null), (kit.Store.Mark(Show), kit.Store.Mark(Season)));
    }

    [Fact]
    public async Task ADownloadedTitlesArtworkIsKeptForOfflineUntilItsRequestGoes()
    {
        await using var kit = new DownloadKit();
        const string Poster = "/api/v2/artwork/local/lantern.jpg";
        await kit.SignedIn.Sync.Replica.WriteAsync(db => (db.Execute("UPDATE shown_metadata SET poster_path = 'local/lantern.jpg' WHERE item_id = ?1", Movie), ReplicaChanges.None));
        kit.Server.On("GET", "/artwork/local/lantern.jpg", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
        var movie = KeepTarget.Title(Movie, ItemKind.Movie, "Lantern");
        await kit.KeptAsync(movie, Movie);

        using var offline = new ServerConnection(FakeServer.Endpoint, FakeServer.Client, "device-token", new Network());
        var cache = new ArtworkCache(offline, downloaded: kit.Store.KeptArt);
        // A tile asks at its own width; the full-size copy kept answers any.
        Assert.Equal([1, 2, 3], await cache.GetAsync($"{Poster}?width=342", TestContext.Current.CancellationToken));

        kit.Store.Remove(movie, Admin);
        Assert.Null(kit.Store.KeptArt(Poster));
    }

    [Fact]
    public async Task AKeptCollectionsOwnArtworkIsKeptForOfflineUntilItsRequestGoes()
    {
        await using var kit = new DownloadKit();
        var saga = Guid.CreateVersion7();
        const string Poster = "/api/v2/artwork/w500/saga.jpg";
        await kit.SignedIn.Sync.Replica.WriteAsync(db =>
        {
            db.Execute("INSERT INTO collection (id, name, poster_path) VALUES (?1, 'Saga', '/saga.jpg')", saga);
            db.Execute("INSERT INTO collection_movie (collection_id, item_id) VALUES (?1, ?2)", saga, Movie);
            return (0, ReplicaChanges.None);
        });
        kit.Server.On("GET", "/artwork/w500/saga.jpg", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([4, 5, 6]) });
        var collection = KeepTarget.Collection(saga, "Saga");

        await kit.KeptAsync(collection, Movie);

        await Until(() => kit.Store.KeptArt(Poster) is not null);
        Assert.Equal([4, 5, 6], kit.Store.KeptArt($"{Poster}?width=342"));
        kit.Store.Remove(collection, Admin);
        Assert.Null(kit.Store.KeptArt(Poster));
    }

    [Fact]
    public async Task WhatATileAddsIsPlannedAsTheReplicaNamesIt()
    {
        await using var kit = new DownloadKit();
        kit.Store.Attach(kit.SignedIn);

        var show = await kit.PlanAsync(KeepTarget.Of(new AddTarget(PlaylistKind.Tv, Show))!);
        var movie = await kit.PlanAsync(KeepTarget.Of(new AddTarget(PlaylistKind.Movies, Movie, EditionId: LanternEdition))!);

        Assert.Equal(("Alpha", true, 2), (show.Target.Name, show.Target.Standing, show.Count));
        Assert.Equal(("Lantern", false, LanternEdition), (movie.Target.Name, movie.Target.Standing, movie.Target.EditionId));
    }

    [Fact]
    public async Task RemovingARequestDeletesWhatOnlyItHeld()
    {
        await using var kit = new DownloadKit();
        var movie = KeepTarget.Title(Movie, ItemKind.Movie, "Lantern");
        var title = await kit.KeptAsync(movie, Movie);
        var episode = KeepTarget.Title(Second, ItemKind.Episode, "Second");
        kit.Store.Keep(await kit.PlanAsync(episode));
        await Until(() => kit.Store.OnDevice(Second, Admin) is not null);

        kit.Store.Remove(movie, Admin);

        Assert.False(File.Exists(kit.Store.FileOf(title.File!)));
        Assert.Null(kit.Store.OnDevice(Movie, Admin));
        Assert.NotNull(kit.Store.OnDevice(Second, Admin));
        Assert.Equal(2500, kit.Store.UsedBytes);
    }

    [Fact]
    public async Task AWipeTakesEveryDownloadAndAnotherServersGoOnAttach()
    {
        await using var kit = new DownloadKit();
        var title = await kit.KeptAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern"), Movie);

        await kit.Store.WipeAsync();

        Assert.False(File.Exists(kit.Store.FileOf(title.File!)));
        Assert.Empty(kit.Store.Requests(Admin));
        Assert.Empty(new DownloadStore(kit.Folder).Titles);
    }

    [Fact]
    public async Task AWipeWaitsOutTheWorkInFlightAndLeavesNothingBehind()
    {
        await using var kit = new DownloadKit();
        var released = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        kit.Server.OnAsync("DELETE", "/profiles/{id}/downloads/{id}", _ => released.Task);
        await kit.KeptAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern"), Movie);
        await Until(() => kit.Server.Sent("DELETE", $"/profiles/{Admin}/downloads/{{id}}").Count == 1);

        var wiping = kit.Store.WipeAsync();

        Assert.False(wiping.IsCompleted);
        released.SetResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        await wiping;
        Assert.False(Directory.Exists(kit.Folder));
    }

    [Fact]
    public async Task ABigRequestAsksFirstUntilTheProfileSaysNotTo()
    {
        await using var kit = new DownloadKit(free: 10_000);
        kit.Store.Attach(kit.SignedIn);
        var show = KeepTarget.Title(Show, ItemKind.Show, "Alpha");

        // 4500 bytes is over a fifth of 10 000 free.
        var plan = await kit.Store.DownloadAsync(show, Admin);
        Assert.NotNull(plan);
        Assert.Empty(kit.Store.Requests(Admin));

        kit.Store.Keep(plan, dontAskAgain: true);
        Assert.False(kit.Store.Settings(Admin).ConfirmBig);
        Assert.Null(await kit.Store.DownloadAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern"), Admin));
        Assert.Equal(2, kit.Store.Requests(Admin).Count);
    }

    [Fact]
    public async Task ATitleThatWouldLeaveTooLittleSpaceWaitsUnclaimedWhileASmallerOneGoes()
    {
        await using var kit = new DownloadKit(free: DownloadStore.ReserveBytes + 2600);
        kit.Store.Attach(kit.SignedIn);

        kit.Store.Keep(await kit.PlanAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern")));
        kit.Store.Keep(await kit.PlanAsync(KeepTarget.Title(Second, ItemKind.Episode, "Second")));
        await Until(() => kit.Store.OnDevice(Second, Admin) is not null);

        Assert.Equal(TitleState.WaitingForSpace, kit.Store.Titles[Movie].State);
        Assert.Equal("Waiting for space", kit.Store.Label(kit.Store.Titles[Movie]));
        Assert.DoesNotContain(kit.Server.Sent("POST", $"/profiles/{Admin}/downloads/batch"),
            s => s.Json.GetProperty("titles").EnumerateArray().Any(t => t.GetProperty("itemId").GetGuid() == Movie));

        kit.Free = 100L << 30;
        await kit.Store.PumpAsync();
        await Until(() => kit.Store.OnDevice(Movie, Admin) is not null);
    }

    [Fact]
    public async Task ATransferCutShortResumesFromWhatArrivedAgainstItsETag()
    {
        await using var kit = new DownloadKit();
        var file = kit.Catalog[Movie].File;
        var ranges = new List<string?>();
        kit.Serve = (_, request, whole) =>
        {
            ranges.Add(request.Headers.Range?.ToString() + " " + request.Headers.IfRange);
            if (ranges.Count == 1)
            {
                var cut = Whole(whole);
                cut.Content = new StreamContent(new CutStream(whole[..1000]));
                cut.Content.Headers.ContentLength = whole.Length;
                return Task.FromResult(cut);
            }
            var rest = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(whole[1000..]) };
            rest.Headers.ETag = new("\"v1\"");
            return Task.FromResult(rest);
        };

        var title = await kit.KeptAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern"), Movie);

        Assert.Equal([" ", "bytes=1000- \"v1\""], ranges);
        Assert.Equal(file, File.ReadAllBytes(kit.Store.FileOf(title.File!)));
        Assert.Null(title.ETag);
    }

    [Fact]
    public async Task RemovingATitleInFlightStopsItsTransferAndReleasesItsClaim()
    {
        await using var kit = new DownloadKit();
        var asked = new TaskCompletionSource();
        var removed = new TaskCompletionSource();
        kit.Serve = async (_, _, whole) =>
        {
            asked.TrySetResult();
            await removed.Task;
            return Whole(whole);
        };
        kit.Store.Attach(kit.SignedIn);
        var movie = KeepTarget.Title(Movie, ItemKind.Movie, "Lantern");
        kit.Store.Keep(await kit.PlanAsync(movie));
        await asked.Task.WaitAsync(TestContext.Current.CancellationToken);

        kit.Store.Remove(movie, Admin);
        removed.SetResult();

        await Until(() => kit.Server.Sent("DELETE", $"/profiles/{Admin}/downloads/{{id}}").Count == 1);
        Assert.Empty(kit.Store.Titles);
        Assert.Empty(kit.Store.Requests(Admin));
        await kit.Store.PumpAsync();
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(kit.Folder, "media")), f => !f.EndsWith(".part", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARefusedTitleFailsAloneAndTryAgainAsksAgain()
    {
        await using var kit = new DownloadKit();
        kit.Server.On("POST", "/profiles/{id}/downloads/batch", sent => FakeServer.Answer(200, $$$"""
            {"results":[{"itemId":"{{{Movie}}}","error":{"code":"conflict","message":"No file."}}]}
            """));
        kit.Store.Attach(kit.SignedIn);
        kit.Store.Keep(await kit.PlanAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern")));
        await Until(() => kit.Store.Titles[Movie].State == TitleState.Failed);
        Assert.True(kit.Store.Titles[Movie].Unkeepable);
        Assert.Equal("Failed: Nothing this device can keep", kit.Store.Label(kit.Store.Titles[Movie]));
        var request = Assert.Single(kit.Store.Requests(Admin));
        Assert.Equal("0 of 1 · Failed: Nothing this device can keep", kit.Store.StateText(request));

        // A conversion that failed fails with the server's word.
        kit.Server.On("POST", "/profiles/{id}/downloads/batch", sent => FakeServer.Answer(200, $$$"""
            {"results":[{"itemId":"{{{Movie}}}","download":{"id":"{{{Guid.CreateVersion7()}}}","itemId":"{{{Movie}}}","container":"mp4","sizeBytes":3000}}]}
            """));
        kit.Server.On("GET", "/downloads/{id}/file", _ => FakeServer.Refusal(500, "internal", "The conversion failed."));
        kit.Store.Retry(kit.Store.Failed(request));
        await Until(() => kit.Store.Titles[Movie].Reason == "The conversion failed.");
    }

    [Fact]
    public async Task AClaimTheServerLostIsMadeAgainOnce()
    {
        await using var kit = new DownloadKit();
        var first = true;
        kit.Serve = (_, _, whole) =>
        {
            if (!first) return Task.FromResult(Whole(whole));
            first = false;
            return Task.FromResult(FakeServer.Refusal(404, "not_found"));
        };

        await kit.KeptAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern"), Movie);

        Assert.Equal(2, kit.Server.Sent("POST", $"/profiles/{Admin}/downloads/batch").Count);
    }

    [Fact]
    public async Task SyncDropsWhatTheServerNoLongerLetsTheProfileKeep()
    {
        await using var kit = new DownloadKit();
        var title = await kit.KeptAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern"), Movie);
        kit.Server.On("POST", "/profiles/{id}/downloads/sync", _ => FakeServer.Answer(200, $$"""{"keep":[],"remove":["{{Movie}}"]}"""));

        await kit.Store.SyncAsync(Admin);

        Assert.Equal([Movie], kit.Server.Sent("POST", $"/profiles/{Admin}/downloads/sync").Last().Json.GetProperty("itemIds").EnumerateArray().Select(i => i.GetGuid()));
        Assert.Empty(kit.Store.Titles);
        Assert.False(File.Exists(kit.Store.FileOf(title.File!)));
    }

    /// <summary>A body that ends in a broken connection after what it holds.</summary>
    private sealed class CutStream(byte[] head) : MemoryStream(head)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            var read = await base.ReadAsync(buffer, cancel);
            return read > 0 ? read : throw new IOException("The connection was reset.");
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            return read > 0 ? read : throw new IOException("The connection was reset.");
        }
    }
}
