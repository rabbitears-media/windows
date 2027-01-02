using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Sync;
using static RabbitEars.Core.Tests.Downloads.DownloadKit;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Downloads;

/// <summary>A kept title playing from its file through the generated client, as the player asks, and the offline state the apps read.</summary>
public class LocalPlaybackTests
{
    private static readonly Guid Other = Guid.Parse("01a2cbfa-621e-7000-8000-000000000001");

    private static async Task<DownloadKit> KeptAsync(params string[] features)
    {
        var kit = new DownloadKit(features: features);
        await kit.KeptAsync(KeepTarget.Title(Movie, ItemKind.Movie, "Lantern"), Movie);
        // Queued writes stay in the queue, where the test reads them.
        kit.Server.OnAsync("POST", "/sync/actions", async _ =>
        {
            await Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken);
            throw new InvalidOperationException();
        });
        return kit;
    }

    private static List<(string Operation, JsonElement Body)> Queue(DownloadKit kit) =>
        [.. Queued(kit.SignedIn.Sync.Replica.Folder).Select(q => (q.Operation, JsonDocument.Parse(q.Body ?? "null").RootElement))];

    [Fact]
    public async Task UnreachedAKeptTitlePlaysFromItsFileAndItsProgressIsQueued()
    {
        await using var kit = await KeptAsync();
        kit.Store.SetSettings(Admin, new DownloadSettings { PreferLocal = false });
        kit.Server.OnAsync("POST", "/playback/sessions", _ => throw new HttpRequestException("unreachable"));
        var api = kit.SignedIn.Api;
        var resume = await kit.SignedIn.Sync.Replica.ReadAsync(db => db.Long("SELECT position_ms FROM watch_state WHERE account_id = ?1 AND item_id = ?2", Admin, Movie));

        // Offline the kept copy plays whatever edition is asked for.
        var stream = await api.Playback.Sessions.PostAsync(new PlaybackRequest { ProfileId = Admin, ItemId = Movie, EditionId = Other });

        Assert.Equal(PlaybackStream_streamKind.File, stream!.StreamKind);
        Assert.Equal(new Uri(kit.Store.FileOf(kit.Store.OnDevice(Movie, Admin)!.File!)), kit.SignedIn.Server.MediaUri(stream.StreamUrl!));
        Assert.Equal((Movie, resume), (stream.MediaFileId, stream.PositionMs));
        await Until(() => kit.SignedIn.Server.Reached == false);
        Assert.True(kit.SignedIn.Offline);
        var session = api.Playback.Sessions[stream.SessionId!.Value];

        await session.Position.PutAsync(new PositionReport { PositionMs = 700_000 });
        var update = await session.Throughput.PutAsync(new ThroughputTelemetry { PositionMs = 800_000 });
        Assert.Equal((PlaybackUpdate_action.Continue, stream.StreamUrl), (update!.Action, update.Stream!.StreamUrl));
        Assert.Equal(800_000, await kit.SignedIn.Sync.Replica.ReadAsync(db => db.Long("SELECT position_ms FROM watch_state WHERE account_id = ?1 AND item_id = ?2", Admin, Movie)));
        // 90% of the runtime is one finished play; nothing after it is saved.
        await session.Position.PutAsync(new PositionReport { PositionMs = 950_000 });
        await session.DeleteAsync(q => q.QueryParameters.PositionMs = 990_000);

        var queued = Queue(kit);
        Assert.Equal(["putWatchState", "recordPlay"], queued.Select(q => q.Operation));
        Assert.Equal(800_000, queued[0].Body.GetProperty("positionMs").GetInt64());
        Assert.Empty(kit.Server.Sent("PUT", "/playback/sessions/{id}/position"));
        // Ended, the session is the server's to answer again.
        await Assert.ThrowsAsync<ApiFailure>(() => session.GetAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AKeptEpisodePlayedFromAShowsButtonQueuesTheRunsMoveOnlyForAServerWithRuns(bool runs)
    {
        await using var kit = await KeptAsync(runs ? ["show-runs"] : []);
        kit.Store.SetSettings(Admin, new DownloadSettings { PreferLocal = true });
        var show = Guid.CreateVersion7();

        var stream = await kit.SignedIn.Api.Playback.Sessions.PostAsync(new PlaybackRequest { ProfileId = Admin, ItemId = Movie, ShowId = show });

        Assert.Equal(PlaybackStream_streamKind.File, stream!.StreamKind);
        Assert.Equal(runs ? ["putShowRun"] : [], Queue(kit).Select(q => q.Operation));
    }

    [Fact]
    public async Task OnlineAPreferredKeptCopyPlaysWithoutTheServerOnlyAtItsOwnEdition()
    {
        await using var kit = await KeptAsync();
        kit.Server.Json("POST", "/playback/sessions", """{"sessionId":"01a2cbfa-621e-7000-8000-000000000002","streamUrl":"/hls/a.m3u8","streamKind":"hls"}""", 201);
        var api = kit.SignedIn.Api;

        var local = await api.Playback.Sessions.PostAsync(new PlaybackRequest { ProfileId = Admin, ItemId = Movie });
        var streamed = await api.Playback.Sessions.PostAsync(new PlaybackRequest { ProfileId = Admin, ItemId = Movie, EditionId = Other });

        Assert.Equal(PlaybackStream_streamKind.File, local!.StreamKind);
        Assert.Equal("/hls/a.m3u8", streamed!.StreamUrl);
        Assert.Single(kit.Server.Sent("POST", "/playback/sessions"));
        // The kept file is the only one: a failure to play it ends the play.
        var failure = await Assert.ThrowsAsync<ApiFailure>(() => api.Playback.Sessions[local.SessionId!.Value].Events.PostAsync(
            new PlaybackEvent { Kind = PlaybackEventKind.Client_failure, PositionMs = 0, Reason = "codec" }));
        Assert.Equal(409, failure.Status);
        Assert.True(kit.SignedIn.Server.Reached);
    }

    [Fact]
    public async Task TilesOfTitlesNotKeptStayGrayUntilTheServerAnswersAndGoingOfflineFiltersToDownloads()
    {
        await using var kit = await KeptAsync();
        // A launch whose first request has yet to end.
        var server = kit.Server.Connect();
        var launch = new SignedIn
        {
            Server = server,
            Sync = kit.SignedIn.Sync,
            Features = kit.SignedIn.Features,
            Me = DownloadKit.Me,
            Live = kit.SignedIn.Live,
            Navigator = new Navigator(),
            Store = new MemoryStore(),
            Downloads = kit.Store,
        };
        kit.Store.Attach(launch);

        Assert.Null(server.Reached);
        Assert.True(kit.Store.Dims(Second));
        Assert.False(kit.Store.Dims(Movie));
        Assert.False(launch.Offline);
        Assert.True(launch.Plays(Second));
        Assert.Null(kit.Store.Kept());

        kit.Server.Json("GET", "/me", "{}");
        await launch.Api.Me.GetAsync();
        await Until(() => server.Reached == true);
        Assert.False(kit.Store.Dims(Second));

        kit.Server.OnAsync("GET", "/me", _ => throw new HttpRequestException("unreachable"));
        await Assert.ThrowsAsync<HttpRequestException>(() => launch.Api.Me.GetAsync());
        await Until(() => kit.Store.DownloadedOnly);
        Assert.True(kit.Store.Dims(Second));
        Assert.False(launch.Plays(Second));
        Assert.True(launch.Plays(Movie));
        Assert.Equal(new HashSet<Guid> { Movie }, kit.Store.Kept());

        // Back, the filter goes as it came; one switched by hand stays.
        kit.Server.Json("GET", "/me", "{}");
        await launch.Api.Me.GetAsync();
        await Until(() => !kit.Store.DownloadedOnly);
        kit.Store.DownloadedOnly = true;
        kit.Server.OnAsync("GET", "/me", _ => throw new HttpRequestException("unreachable"));
        await Assert.ThrowsAsync<HttpRequestException>(() => launch.Api.Me.GetAsync());
        await Until(() => server.Reached == false);
        kit.Server.Json("GET", "/me", "{}");
        await launch.Api.Me.GetAsync();
        await Until(() => server.Reached == true);
        Assert.True(kit.Store.DownloadedOnly);
    }
}
