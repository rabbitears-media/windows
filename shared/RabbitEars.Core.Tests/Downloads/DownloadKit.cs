using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Session;
using RabbitEars.Core.Tests.Sync;

namespace RabbitEars.Core.Tests.Downloads;

/// <summary>
/// A server of the contract's catalog that answers downloads: resolve, claim, file, describe,
/// release and sync, of titles the test lists with their sizes.
/// </summary>
internal sealed class DownloadKit : IAsyncDisposable
{
    public static readonly Guid Movie = SyncKit.Started;
    public static readonly Guid LanternEdition = Guid.Parse("01a2d45c-7107-7410-b693-9e60d4a6917d");
    public static readonly Guid Movies = Guid.Parse("01a2d45c-7102-7cb2-8f13-b116e2d817de");
    public static readonly Guid Show = Guid.Parse("01a2d45c-7108-7aea-bcd3-da20f7abb5d0");
    public static readonly Guid Season = Guid.Parse("01a2d45c-7109-7b3b-933a-2d36abe6ebee");
    public static readonly Guid Pilot = SyncKit.Watched;
    public static readonly Guid Second = Guid.Parse("01a2d45c-710e-70ca-bf0a-7933e2824286");
    public static readonly Guid Tv = Guid.Parse("01a2d45c-7104-7195-82a6-b9a23fb7a2db");

    private readonly Scratch scratch = new();

    public DownloadKit(long free = 100L << 30, params string[] features)
    {
        Free = free;
        Catalog[Movie] = ("movie", Movies, Bytes(3000, 1), false);
        Catalog[Pilot] = ("episode", Tv, Bytes(2000, 2), true);
        Catalog[Second] = ("episode", Tv, Bytes(2500, 3), false);
        Server
            .On("POST", "/profiles/{id}/downloads/resolve", sent => FakeServer.Answer(200, Resolution(sent)))
            .On("POST", "/profiles/{id}/downloads/batch", sent => FakeServer.Answer(200, Batch(sent)))
            .OnAsync("GET", "/downloads/{id}/file", File)
            .On("GET", "/profiles/{id}/downloads/{id}", sent => FakeServer.Answer(200, Described(DownloadOf(sent))))
            .On("DELETE", "/profiles/{id}/downloads/{id}", _ => FakeServer.Answer(204))
            .On("POST", "/profiles/{id}/downloads/sync", _ => FakeServer.Answer(200, """{"keep":[],"remove":[]}"""));
        Store = new DownloadStore(Path.Combine(scratch.Folder, "Downloads"), () => Free, pollInterval: TimeSpan.FromMilliseconds(20));
        SignedIn = Server.SignIn(Me, features, downloads: Store);
    }

    public static Me Me => new() { ActiveProfileId = SyncKit.Admin, Profiles = [new Account { Id = SyncKit.Admin, Kind = AccountKind.Adult }] };

    public FakeServer Server { get; } = new();

    public DownloadStore Store { get; }

    public SignedIn SignedIn { get; }

    public long Free { get; set; }

    /// <summary>By item: its kind, library, file and whether the profile watched it, as the server resolves it.</summary>
    public Dictionary<Guid, (string Kind, Guid Library, byte[] File, bool Watched)> Catalog { get; } = [];

    /// <summary>By download id: the item the server claimed it for.</summary>
    public ConcurrentDictionary<Guid, Guid> Claims { get; } = [];

    /// <summary>Answers each file fetch, of the item, the request and the whole file; by default the whole file with a strong ETag.</summary>
    public Func<Guid, HttpRequestMessage, byte[], Task<HttpResponseMessage>> Serve { get; set; } = (_, _, file) => Task.FromResult(Whole(file));

    public string Folder => Store.Folder;

    public static byte[] Bytes(int count, byte seed) => [.. Enumerable.Range(0, count).Select(i => (byte)(i * 7 + seed))];

    public static HttpResponseMessage Whole(byte[] file)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) };
        response.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
        return response;
    }

    public Task<DownloadPlan> PlanAsync(KeepTarget target) => Store.PlanAsync(target, SyncKit.Admin);

    public async Task<StoredTitle> KeptAsync(KeepTarget target, Guid item)
    {
        Store.Attach(SignedIn);
        Store.Keep(await PlanAsync(target));
        await SyncKit.Until(() => Store.OnDevice(item, SyncKit.Admin) is not null);
        return Store.OnDevice(item, SyncKit.Admin)!;
    }

    public async ValueTask DisposeAsync()
    {
        await Store.DetachAsync();
        scratch.Dispose();
    }

    private string Resolution(Sent sent)
    {
        var titles = sent.Json.GetProperty("titles").EnumerateArray().Select(t =>
        {
            var id = t.GetProperty("itemId").GetGuid();
            var (kind, library, file, watched) = Catalog[id];
            return new Dictionary<string, object?>
            {
                ["itemId"] = id,
                ["kind"] = kind,
                ["libraryId"] = library,
                ["editionId"] = id == Movie ? LanternEdition : null,
                ["runtimeMs"] = 1_000_000L,
                ["available"] = true,
                ["quality"] = t.GetProperty("quality").GetString(),
                ["verdict"] = "direct_play",
                ["container"] = "mp4",
                ["sizeBytes"] = (long)file.Length,
                ["estimated"] = false,
                ["watched"] = watched,
                ["positionMs"] = 0L,
            };
        }).ToList();
        return JsonSerializer.Serialize(new Dictionary<string, object> { ["titles"] = titles, ["sizeBytes"] = titles.Sum(t => (long)t["sizeBytes"]!) });
    }

    private string Batch(Sent sent)
    {
        var profile = Guid.Parse(sent.Path.Split('/')[2]);
        var results = sent.Json.GetProperty("titles").EnumerateArray().Select(t =>
        {
            var item = t.GetProperty("itemId").GetGuid();
            var id = Guid.CreateVersion7();
            Claims[id] = item;
            return new Dictionary<string, object> { ["itemId"] = item, ["download"] = Download(id, profile, item) };
        });
        return JsonSerializer.Serialize(new Dictionary<string, object> { ["results"] = results.ToList() });
    }

    private Guid DownloadOf(Sent sent) => Guid.Parse(sent.Path.Split('/')[^1]);

    private string Described(Guid id) => JsonSerializer.Serialize(Download(id, SyncKit.Admin, Claims[id]));

    private Dictionary<string, object?> Download(Guid id, Guid profile, Guid item) => new()
    {
        ["id"] = id,
        ["profileId"] = profile,
        ["itemId"] = item,
        ["mediaFileId"] = item,
        ["quality"] = "1080p",
        ["status"] = "ready",
        ["container"] = "mp4",
        ["sizeBytes"] = (long)Catalog[item].File.Length,
        ["subtitles"] = Array.Empty<object>(),
        ["url"] = $"/api/v2/downloads/{id}/file",
    };

    private Task<HttpResponseMessage> File(Sent sent)
    {
        var item = Claims[Guid.Parse(sent.Path.Split('/')[2])];
        return Serve(item, sent.Request, Catalog[item].File);
    }
}
