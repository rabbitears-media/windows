using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Downloads;

/// <summary>
/// The device's downloads: each profile's requests, and the one stored copy of each title they
/// cover, reference counted across requests and profiles. What the titles are and how far each
/// profile has watched them is the replica's. Safe to use from any thread; <see cref="Changed"/>
/// is raised on the context the store was made or first attached on.
/// </summary>
public sealed partial class DownloadStore
{
    /// <summary>More titles than this, or a bigger share of the free storage, asks first.</summary>
    public const int BigCount = 50;

    public const double BigShare = 0.2;

    /// <summary>A title waits rather than leave the device less free storage than this.</summary>
    public const long ReserveBytes = 2L << 30;

    public const string Unkeepable = "Nothing this device can keep";

    private readonly Lock gate = new();
    private SynchronizationContext? context = SynchronizationContext.Current;
    private readonly Func<long> freeBytes;
    private readonly TimeProvider time;
    private readonly TimeSpan pollInterval;
    private DownloadLedger ledger;
    private readonly Dictionary<Guid, HashSet<Guid>> playableSets = [];
    private SignedIn? link;

    /// <summary>Stand-ins for the work the store runs in the background, each done once its work ends; detaching waits them out.</summary>
    private readonly HashSet<Task> working = [];

    /// <param name="folder">Where the ledger and media live; made as needed.</param>
    /// <param name="freeBytes">The free storage now; by default the drive's that holds folder.</param>
    /// <param name="pollInterval">The first wait before a pump the server stopped goes again.</param>
    public DownloadStore(string folder, Func<long>? freeBytes = null, TimeProvider? time = null, TimeSpan? pollInterval = null)
    {
        Folder = folder;
        this.freeBytes = freeBytes ?? (() => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace);
        this.time = time ?? TimeProvider.System;
        this.pollInterval = pollInterval ?? TimeSpan.FromSeconds(3);
        ledger = Read(LedgerFile);
    }

    public string Folder { get; }

    /// <summary>What the device plays, for the snapshot each resolve and claim sends; by default H.264 and AAC at 1080p.</summary>
    public Func<Task<CapabilitySnapshot>> Snapshot { get; init; } = () => Task.FromResult(Capabilities.Snapshot(
        new DecoderSupport(false, false, false, false, false), new DeviceFacts(ClientName.Windows, 1920, 1080), false, QualityChoice.Original));

    /// <summary>Raised after any change to what the store holds or shows, the server's reach included.</summary>
    public event Action? Changed;

    private string LedgerFile => Path.Combine(Folder, "ledger.json");

    private string Media => Path.Combine(Folder, "media");

    public string FileOf(string name) => Path.Combine(Media, name);

    private string ArtFolder => Path.Combine(Folder, "art");

    /// <summary>One file per address whatever its query asks, as a width or a cover's version.</summary>
    private string ArtFileOf(string address) => Path.Combine(ArtFolder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address.Split('?')[0]))));

    /// <summary>The artwork kept with the downloads at an address, whatever width it asks for; null when none is.</summary>
    public byte[]? KeptArt(string url)
    {
        try
        {
            return File.ReadAllBytes(ArtFileOf(url));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Signing in and out

    /// <summary>
    /// Signed in: a different server's downloads go first; a local play's watch state goes to the
    /// session's queue. Kept titles then sync and fetch whenever the server is reached.
    /// </summary>
    public void Attach(SignedIn signedIn)
    {
        context ??= SynchronizationContext.Current;
        Unlink();
        lock (gate)
        {
            if (ledger.Server is { } server && server != signedIn.ServerIdentity) WipeFiles();
            ledger.Server = signedIn.ServerIdentity;
            link = signedIn;
            Save();
        }
        signedIn.Server.Local = AnswerAsync;
        signedIn.Server.ReachedChanged += Reached;
        signedIn.MeChanged += ProfileMaybeChanged;
        signedIn.Sync.Foregrounded += SyncActive;
        profile = signedIn.Me.ActiveProfileId;
        Tell();
        if (signedIn.Server.Reached == true) SyncActive();
    }

    /// <summary>
    /// Signed out, or between servers: transfers and syncs stop, and what is kept stays. Completes
    /// once no work the store started still runs, so nothing touches its folder after.
    /// </summary>
    public Task DetachAsync()
    {
        Unlink();
        return DrainAsync();
    }

    /// <summary>Signed out or revoked: once the work in flight has stopped, every download and what describes it goes.</summary>
    public async Task WipeAsync()
    {
        await DetachAsync().ConfigureAwait(false);
        lock (gate) WipeFiles();
        Tell();
    }

    private void Unlink()
    {
        SignedIn? was;
        lock (gate)
        {
            was = link;
            link = null;
            StopTransfers();
            sessions.Clear();
        }
        if (was is null) return;
        was.Server.Local = null;
        was.Server.ReachedChanged -= Reached;
        was.MeChanged -= ProfileMaybeChanged;
        was.Sync.Foregrounded -= SyncActive;
        Tell();
    }

    /// <summary>A profile the server no longer knows: its requests go, and what only they held.</summary>
    public void Wipe(Guid profile)
    {
        lock (gate)
        {
            ledger.Requests.RemoveAll(r => r.ProfileId == profile);
            ledger.Settings.Remove(profile);
            Collect();
        }
    }

    private Guid? profile;

    private void ProfileMaybeChanged()
    {
        if (link?.Me.ActiveProfileId is not { } now || now == profile) return;
        profile = now;
        Tell();
        SyncActive();
    }

    private void SyncActive()
    {
        if (link?.Me.ActiveProfileId is { } active && !link.Offline) Start(() => SyncAsync(active));
    }

    /// <summary>Runs work in the background, tracked from before it starts until it ends, so detaching waits it out.</summary>
    private void Start(Func<Task> work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) working.Add(done.Task);
        Task task;
        try
        {
            task = work();
        }
        catch (Exception e)
        {
            task = Task.FromException(e);
        }
        task.ContinueWith(_ =>
        {
            lock (gate) working.Remove(done.Task);
            done.SetResult();
        }, TaskScheduler.Default);
    }

    /// <summary>Waits until no work the store started still runs, whatever each came to.</summary>
    private async Task DrainAsync()
    {
        while (true)
        {
            Task[] running;
            lock (gate) running = [.. working];
            if (running.Length == 0) return;
            await Task.WhenAll(running).ConfigureAwait(false);
        }
    }

    private void WipeFiles()
    {
        StopTransfers();
        if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        ledger = new DownloadLedger();
    }

    // Reading

    public IReadOnlyDictionary<Guid, StoredTitle> Titles
    {
        get { lock (gate) return new Dictionary<Guid, StoredTitle>(ledger.Titles); }
    }

    public IReadOnlyList<DownloadRequest> Requests(Guid profile)
    {
        lock (gate) return ledger.Requests.Where(r => r.ProfileId == profile).ToList();
    }

    public DownloadRequest? Request(KeepTarget target, Guid profile)
    {
        lock (gate) return ledger.Requests.FirstOrDefault(r => r.ProfileId == profile && r.Target.Equals(target));
    }

    /// <summary>The title's stored copy when the profile's requests cover it and it is all on the device.</summary>
    public StoredTitle? OnDevice(Guid item, Guid profile)
    {
        lock (gate)
            return ledger.Titles.TryGetValue(item, out var title) && title.State == TitleState.OnDevice
                && ledger.Requests.Any(r => r.ProfileId == profile && r.Titles.Contains(item)) ? title : null;
    }

    /// <summary>
    /// What the profile can play from this device: each title on it, and each season, show, album,
    /// artist and channel that holds one.
    /// </summary>
    public IReadOnlySet<Guid> Playable(Guid profile)
    {
        lock (gate)
        {
            if (playableSets.TryGetValue(profile, out var ids)) return ids;
            ids = [];
            foreach (var id in ledger.Requests.Where(r => r.ProfileId == profile).SelectMany(r => r.Titles))
                if (ledger.Titles.TryGetValue(id, out var title) && title.State == TitleState.OnDevice)
                {
                    ids.Add(id);
                    ids.UnionWith(title.Above);
                }
            return playableSets[profile] = ids;
        }
    }

    public long UsedBytes
    {
        get { lock (gate) return ledger.Titles.Values.Where(t => t.HoldsSpace).Sum(t => t.SizeBytes); }
    }

    /// <summary>The bytes a request's titles take, shared ones included.</summary>
    public long SizeBytes(DownloadRequest request)
    {
        lock (gate) return request.Titles.Sum(id => ledger.Titles.GetValueOrDefault(id)?.SizeBytes ?? 0);
    }

    /// <summary>The request's state as one line: on the device, or how far along and what holds it up.</summary>
    public string StateText(DownloadRequest request)
    {
        lock (gate)
        {
            var titles = request.Titles.Select(id => ledger.Titles.GetValueOrDefault(id)).OfType<StoredTitle>().ToList();
            var done = titles.Count(t => t.State == TitleState.OnDevice);
            if (done == titles.Count) return "On this device";
            var blocker = titles.FirstOrDefault(t => t.State is not (TitleState.OnDevice or TitleState.Pending));
            return $"{done} of {titles.Count} · {(blocker is null ? "Waiting" : Label(blocker))}";
        }
    }

    /// <summary>The titles of a request that failed, for Try Again.</summary>
    public IReadOnlyList<Guid> Failed(DownloadRequest request)
    {
        lock (gate) return request.Titles.Where(id => ledger.Titles.GetValueOrDefault(id)?.State == TitleState.Failed).ToList();
    }

    /// <summary>What the Downloads list says of a title, with a transfer's share as fetched now.</summary>
    public string Label(StoredTitle title) => title.State switch
    {
        TitleState.Pending => "Waiting",
        TitleState.WaitingForSpace => "Waiting for space",
        TitleState.Preparing => "Preparing",
        TitleState.Downloading => $"Downloading {(int)(shares.GetValueOrDefault(title.ItemId) * 100)}%",
        TitleState.OnDevice => "On this device",
        _ => $"Failed: {title.Reason}",
    };

    // Preferences

    public DownloadSettings Settings(Guid profile)
    {
        lock (gate) return ledger.Settings.GetValueOrDefault(profile) ?? new DownloadSettings();
    }

    public void SetSettings(Guid profile, DownloadSettings settings)
    {
        bool keepMoved;
        lock (gate)
        {
            var before = ledger.Settings.GetValueOrDefault(profile) ?? new DownloadSettings();
            ledger.Settings[profile] = settings;
            keepMoved = settings.KeepsWatched != before.KeepsWatched || !settings.Keep.OrderBy(k => k.Key).SequenceEqual(before.Keep.OrderBy(k => k.Key));
            Save();
        }
        Tell();
        if (keepMoved) Start(() => ApplyKeepPolicyAsync(profile));
    }

    // Requests

    /// <summary>Whether the plan is big enough to ask about, unless the profile said not to.</summary>
    public bool NeedsConfirmation(DownloadPlan plan) =>
        Settings(plan.ProfileId).ConfirmBig && (plan.Count > BigCount || plan.SizeBytes > BigShare * freeBytes());

    /// <summary>Keeps a planned request; Don't ask again stops the profile's big-request question here.</summary>
    public void Keep(DownloadPlan plan, bool dontAskAgain = false)
    {
        lock (gate)
        {
            if (dontAskAgain) ledger.Settings[plan.ProfileId] = (ledger.Settings.GetValueOrDefault(plan.ProfileId) ?? new()) with { ConfirmBig = false };
            Apply(plan.Titles, plan.Target, plan.ProfileId, plan.Quality);
        }
        Start(PumpAsync);
        if (plan.Target.Scope != KeepScope.Item) Start(() => DescribeAsync(plan.Target, plan.ProfileId));
    }

    /// <summary>Takes a request away; titles no other request holds leave the device.</summary>
    public void Remove(KeepTarget target, Guid profile)
    {
        lock (gate)
        {
            ledger.Requests.RemoveAll(r => r.ProfileId == profile && r.Target.Equals(target));
            Collect();
        }
    }

    /// <summary>Asks again for titles that failed, the server's refusals included.</summary>
    public void Retry(IEnumerable<Guid> items)
    {
        lock (gate)
        {
            foreach (var id in items)
                if (ledger.Titles.TryGetValue(id, out var title) && title.State == TitleState.Failed)
                    ledger.Titles[id] = title with { State = TitleState.Pending, Reason = null };
            Save();
        }
        Tell();
        Start(PumpAsync);
    }

    /// <summary>
    /// What a request for target keeps of a resolution: everything available of a known kind, but in
    /// a standing request not the watched titles of a library that removes them.
    /// </summary>
    private List<DownloadTitle> Kept(IEnumerable<DownloadTitle> resolved, KeepTarget target, Guid profile)
    {
        var settings = Settings(profile);
        return resolved.Where(t => t is { Available: true, ItemId: not null, LibraryId: not null, Kind: { } kind }
            && !(target.Standing && t.Watched == true && !settings.Keeps(t.LibraryId.Value, DownloadSettings.LibraryOf(kind)))).ToList();
    }

    /// <summary>
    /// Sets what a request covers from a resolution, as <see cref="Kept"/> filters it. New titles wait
    /// to download, each at its library's quality; dropped ones go when nothing else holds them.
    /// </summary>
    private void Apply(IEnumerable<DownloadTitle> resolved, KeepTarget target, Guid profile, DownloadQuality quality)
    {
        var settings = ledger.Settings.GetValueOrDefault(profile) ?? new DownloadSettings();
        var covered = Kept(resolved, target, profile);
        ledger.Settings[profile] = settings;
        var ids = covered.Select(t => t.ItemId!.Value).ToList();
        var at = ledger.Requests.FindIndex(r => r.ProfileId == profile && r.Target.Equals(target));
        if (at >= 0) ledger.Requests[at] = ledger.Requests[at] with { Titles = ids };
        else ledger.Requests.Add(new DownloadRequest(profile, target, quality, ids, time.GetUtcNow()));
        foreach (var title in covered.Where(t => !ledger.Titles.ContainsKey(t.ItemId!.Value)))
        {
            var kind = title.Kind!.Value;
            ledger.Titles[title.ItemId!.Value] = new StoredTitle
            {
                ItemId = title.ItemId.Value,
                Kind = kind,
                LibraryId = title.LibraryId!.Value,
                EditionId = title.EditionId,
                Quality = title.Quality ?? settings.Quality(title.LibraryId.Value, DownloadSettings.LibraryOf(kind)),
                SizeBytes = title.SizeBytes ?? 0,
                RuntimeMs = title.RuntimeMs,
            };
        }
        Collect();
    }

    /// <summary>Drops from the profile's requests what the server says it may no longer keep.</summary>
    private void Drop(IReadOnlySet<Guid> items, Guid profile)
    {
        if (items.Count == 0) return;
        for (var i = 0; i < ledger.Requests.Count; i++)
            if (ledger.Requests[i].ProfileId == profile)
                ledger.Requests[i] = ledger.Requests[i] with { Titles = ledger.Requests[i].Titles.Where(id => !items.Contains(id)).ToList() };
        Collect();
    }

    /// <summary>
    /// Deletes every stored title no request holds, with its files, and any file in the media folder
    /// no stored title holds; its transfer stops and the server lets its claim go. Under the gate.
    /// </summary>
    private void Collect()
    {
        var held = ledger.Requests.SelectMany(r => r.Titles).ToHashSet();
        foreach (var (id, title) in ledger.Titles.Where(t => !held.Contains(t.Key)).ToList())
        {
            if (transfers.Remove(id, out var transfer)) transfer.Cancel();
            if (title.Claim is { } claim && link is { } signedIn) Start(() => ReleaseAsync(claim, signedIn, attached.Token));
            ledger.Titles.Remove(id);
        }
        // Each media file's name starts with its title's id, so one whose title is gone is stale.
        if (Directory.Exists(Media))
            foreach (var file in Directory.EnumerateFiles(Media))
            {
                var name = Path.GetFileName(file);
                if (name.Length < 36 || !Guid.TryParse(name[..36], out var id) || !ledger.Titles.ContainsKey(id)) TryDelete(file);
            }
        var art = ledger.Titles.Values.SelectMany(t => t.Art).Concat(ledger.Requests.SelectMany(r => r.Art)).Select(ArtFileOf).ToHashSet();
        if (Directory.Exists(ArtFolder))
            foreach (var file in Directory.EnumerateFiles(ArtFolder))
                if (!art.Contains(file)) TryDelete(file);
        Save();
        Tell();
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException)
        {
            // A transfer still writing it; the next collect takes it.
        }
    }

    private void Update(Guid item, Func<StoredTitle, StoredTitle> change)
    {
        if (ledger.Titles.TryGetValue(item, out var title)) ledger.Titles[item] = change(title);
    }

    // The ledger file

    private static DownloadLedger Read(string file)
    {
        DownloadLedger ledger;
        try
        {
            ledger = File.Exists(file) ? JsonSerializer.Deserialize(File.ReadAllText(file), DownloadJson.Default.DownloadLedger) ?? new() : new();
        }
        catch (JsonException)
        {
            ledger = new();
        }
        // A transfer the last launch left goes again.
        foreach (var (id, title) in ledger.Titles.ToList())
            if (title.State is TitleState.Preparing or TitleState.Downloading) ledger.Titles[id] = title with { State = TitleState.Pending };
        return ledger;
    }

    /// <summary>Writes the ledger whole, under the gate.</summary>
    private void Save()
    {
        playableSets.Clear();
        Directory.CreateDirectory(Folder);
        var next = LedgerFile + ".next";
        File.WriteAllText(next, JsonSerializer.Serialize(ledger, DownloadJson.Default.DownloadLedger));
        File.Move(next, LedgerFile, overwrite: true);
    }

    private void Tell()
    {
        if (context is null) Changed?.Invoke();
        else context.Post(_ => Changed?.Invoke(), null);
    }
}
