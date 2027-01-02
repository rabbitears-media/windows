using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Microsoft.Kiota.Serialization.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Artwork;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Live;
using RabbitEars.Core.Server;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Session;

/// <summary>Where the app is, from launch to sign-out; each app shows one root page per phase.</summary>
public enum Phase
{
    /// <summary>A launch is reading the stored session.</summary>
    Starting,

    /// <summary>Asks for the server's address: <see cref="AppSession.Server"/>.</summary>
    Server,

    /// <summary>A local server answered only over plain http: <see cref="AppSession.Server"/>'s warning, until the person agrees or goes back.</summary>
    Unencrypted,

    /// <summary>Email and password: <see cref="AppSession.SignIn"/>.</summary>
    SignIn,

    /// <summary>An invite code, on the desktop: <see cref="AppSession.Join"/>.</summary>
    Join,

    /// <summary>The Xbox's TV link code: <see cref="AppSession.Link"/>.</summary>
    Link,

    /// <summary>An adult in several households picks this device's: <see cref="AppSession.Household"/>.</summary>
    Household,

    /// <summary>Who's watching: <see cref="AppSession.Who"/>.</summary>
    Who,

    /// <summary>A profile is browsing: <see cref="AppSession.SignedIn"/>.</summary>
    Ready,

    /// <summary>The server answered with what this build can't use: <see cref="AppSession.Mismatch"/>.</summary>
    Mismatched,

    /// <summary>The stored server did not answer; the session is kept for Retry.</summary>
    Unreachable,
}

/// <summary>An adult's Remember profile and Skip PIN on this device, with the profile last picked here.</summary>
public sealed record ProfileMemory(bool Remember, bool SkipPin, Guid? LastProfileId = null);

/// <summary>
/// The app from launch to sign-out, the one owner of the signed-in state: which server, the
/// device's token, the household and the active profile. Pages bind the view model of the current
/// <see cref="Phase"/>; the app calls <see cref="LaunchAsync"/> once and <see cref="SetForeground"/>
/// as it is shown and hidden.
/// </summary>
public sealed partial class AppSession : ObservableObject
{
    private const string ServerSetting = "server";
    private const string PinSetting = "server-pin";
    private const string NameSetting = "server-name";
    private const string VersionSetting = "server-version";

    /// <summary>The zone the stored server keeps station days and hours in, as its Health last named it.</summary>
    private const string ZoneSetting = "server-zone";
    private const string TokenSecret = "token";
    private const string PlainSetting = "plain-http-servers";

    /// <summary>The stored server's features as its Health last named them, space-separated, for a launch that opens before it answers.</summary>
    private const string FeaturesSetting = "server-features";

    internal const string CantReach = "Can’t reach that server.";

    /// <summary>The server's id from Me, which a server found at a new address must answer with.</summary>
    private const string IdSetting = "server-id";

    /// <summary>The pin of the server's own key from Me, which a server found at a new address must present, a public server's too.</summary>
    private const string KeySetting = "server-key";

    /// <summary>Where a server only its own network reaches was last found, when not at the address signed in at, which stays its identity.</summary>
    private const string AddressSetting = "server-address";

    private readonly HttpMessageHandler? transport;
    private ServerConnection? connection;
    private LiveEvents? live;
    private SyncSession? sync;

    /// <summary>The last sync session's end, a sign-out's last flush and wipe among them, which the next open waits on.</summary>
    private Task ending = Task.CompletedTask;

    private Me? me;
    private ServerFeatures features = ServerFeatures.None;
    private Guid? browsing;
    private Task locking = Task.CompletedTask;
    private bool foreground = true;

    /// <summary>The profile browsing was switched to here alone, the server unanswered; it is told once it answers.</summary>
    private bool switchedOffline;

    private Task telling = Task.CompletedTask;

    /// <summary>Lines said while no profile was browsing, said once one is.</summary>
    private readonly List<string> unsaid = [];

    /// <param name="replicaFolder">Where the signed-in server's replica and unsent actions are kept, in the app's own data.</param>
    /// <param name="transport">The network, which tests replace; by default each connection's own.</param>
    public AppSession(ClientInfo client, IAppStore store, string replicaFolder, HttpMessageHandler? transport = null, TimeProvider? time = null)
    {
        Client = client;
        Store = store;
        ReplicaFolder = replicaFolder;
        Shelf = new ArtworkShelf(Path.Combine(replicaFolder, "artwork"));
        this.transport = transport;
        Time = time ?? TimeProvider.System;
        Reporter = new ErrorReporter(client.AppVersion, Time);
        DeviceName = client.DeviceModel;
        // A test's transport reaches no real network, so no handshake completes unless the test gives one.
        Probe = transport is null ? global::RabbitEars.Core.Server.ServerKey.PresentedAsync : (_, _, _) => Task.FromException<string>(new IOException("No network."));
        Discovery = transport is null ? new UdpDiscovery() : null;
        Server = new ServerViewModel(this);
        Launching = new LaunchProgress(Time);
    }

    public ClientInfo Client { get; }

    public IAppStore Store { get; }

    public string ReplicaFolder { get; }

    /// <summary>The signed-in server's artwork kept for when it can't send it; it goes with the replica.</summary>
    public ArtworkShelf Shelf { get; }

    public TimeProvider Time { get; }

    public ErrorReporter Reporter { get; }

    /// <summary>What the server's device list calls this device; the device model unless the app knows its name.</summary>
    public string DeviceName { get; init; }

    /// <summary>The TLS key a handshake at a host and port presents, for trust on first use.</summary>
    internal Func<string, int, CancellationToken, Task<string>> Probe { get; init; }

    /// <summary>Finds servers on the local network while the Server page shows; none under test.</summary>
    public IServerDiscovery? Discovery { get; init; }

    /// <summary>The device's downloads, which each browsing session attaches; none where nothing downloads, as on Xbox.</summary>
    public DownloadStore? Downloads { get; init; }

    [ObservableProperty]
    public partial Phase Phase { get; private set; }

    /// <summary>The splash over a launch and over each start of browsing after it; up from the start, as a launch is.</summary>
    public LaunchProgress Launching { get; }

    /// <summary>For the Server and Unencrypted phases; kept, with what was typed, for the whole session.</summary>
    public ServerViewModel Server { get; }

    [ObservableProperty]
    public partial SignInViewModel? SignIn { get; private set; }

    [ObservableProperty]
    public partial JoinViewModel? Join { get; private set; }

    [ObservableProperty]
    public partial LinkViewModel? Link { get; private set; }

    [ObservableProperty]
    public partial HouseholdViewModel? Household { get; private set; }

    [ObservableProperty]
    public partial WhoViewModel? Who { get; private set; }

    /// <summary>A new one each time a profile starts browsing; every screen behind sign-in takes it.</summary>
    [ObservableProperty]
    public partial SignedIn? SignedIn { get; private set; }

    [ObservableProperty]
    public partial VersionMismatch? Mismatch { get; private set; }

    /// <summary>At Unreachable: the launch waits for a library this build can read, which the server must send.</summary>
    [ObservableProperty]
    public partial bool LibraryHeld { get; private set; }

    /// <summary>
    /// A line the person reads over whatever shows, as the replica's notices: a change the server
    /// refused, changes lost, an update needed. Held until a profile is browsing.
    /// </summary>
    public event Action<string>? Said;

    /// <summary>The name of the server signed in at or being signed in at, as it last said; "Rabbit Ears" until one has.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LaunchServer))]
    public partial string ServerName { get; private set; } = SessionText.ProductName;

    /// <summary>The stored server's address, as the launch and Can't reach show it; empty before one is chosen.</summary>
    public string ServerAddress => StoredEndpoint()?.Display ?? "";

    /// <summary>Whether the stored server is reached over TLS, as the launch's lock shows.</summary>
    public bool ServerEncrypted => StoredEndpoint()?.Encrypted != false;

    /// <summary>The launch's server: the name it last said, else its address.</summary>
    public string LaunchServer => ServerName == SessionText.ProductName ? ServerAddress : ServerName;

    /// <summary>A link from outside the app, held until a profile is browsing; a later one replaces it.</summary>
    [ObservableProperty]
    public partial DeepLink? PendingLink { get; private set; }

    /// <summary>The device's server connection while signed in, as for avatars at Who's watching.</summary>
    public ServerConnection? Connection => connection;

    /// <summary>The signed-in server's replica, from launch or sign-in to sign-out, at Who's watching too.</summary>
    internal SyncSession? Sync => sync;

    /// <summary>
    /// The signed-in adult's Remember profile and Skip PIN on this device; on by default on the
    /// desktop, off on the Xbox, which always opens on Who's watching.
    /// </summary>
    public ProfileMemory Memory
    {
        get
        {
            var blank = new ProfileMemory(Client.Name == ClientName.Windows, Client.Name == ClientName.Windows);
            if (MemoryKey is not { } key || Store.Get(key)?.Split(' ') is not [var remember, var skip, var last]) return blank;
            return new ProfileMemory(remember == "1", skip == "1", Guid.TryParse(last, out var id) ? id : null);
        }
        set
        {
            if (MemoryKey is not { } key) return;
            Store.Set(key, $"{(value.Remember ? 1 : 0)} {(value.SkipPin ? 1 : 0)} {value.LastProfileId}");
            OnPropertyChanged();
        }
    }

    // Account ids are per server; the signed-in address's authority survives a move to TLS or to a new address.
    private string? MemoryKey => connection is not null && me?.Account?.Id is { } id && Identity is { } at ? $"profile-memory {at} {id}" : null;

    private string? Identity => StoredEndpoint()?.BaseUri.Authority;

    /// <summary>The household members to pick from: each with an id and a name, not invited nor removed.</summary>
    internal IReadOnlyList<Account> Profiles => Pickable(me);

    private static List<Account> Pickable(Me? from) =>
        from?.Profiles?.Where(p => p.Id is not null && !string.IsNullOrEmpty(p.Name) && p.Pending != true && p.RevokedAt is null).ToList() ?? [];

    internal Me? Me => me;

    /// <summary>
    /// Resumes the stored session, or asks for a server or a sign-in when there is none, it was
    /// revoked, or its server is plain http the person has not agreed to. Retry runs it again.
    /// </summary>
    [RelayCommand]
    public async Task LaunchAsync(CancellationToken cancel = default)
    {
        EndSession();
        Mismatch = null;
        Phase = Phase.Starting;
        var endpoint = StoredEndpoint();
        if (endpoint is null || !Secure(endpoint))
        {
            Launching.Start();
            ShowServer();
            return;
        }
        ServerName = Store.Get(NameSetting) ?? SessionText.ProductName;
        if (Store.GetSecret(TokenSecret) is not { } token)
        {
            Launching.Start();
            ShowSignIn(endpoint);
            return;
        }
        Launching.Start(LaunchStage.Opening, LaunchStage.Loading, LaunchStage.Home);
        Launching.Begin(LaunchStage.Opening);
        var signedIn = Connect(Hinted(endpoint), token);
        if (!await OpenSyncAsync(signedIn, fresh: false) || !await UpdateLibraryAsync(signedIn)) return;
        if (await KeptMeAsync() is { } kept)
        {
            // Off the way in, as a launch offline must not wait on the server.
            _ = LearnAsync(signedIn.Endpoint, cancel);
            features = new ServerFeatures(Store.Get(FeaturesSetting)?.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            await EnterAsync(kept, launching: true, [], cancel);
            await RefreshAsync(signedIn);
            return;
        }
        var health = LearnAsync(signedIn.Endpoint, cancel);
        Launching.Begin(LaunchStage.Account);
        Me? fresh;
        try
        {
            fresh = await signedIn.Api.Me.GetAsync(cancellationToken: cancel);
        }
        // Only the server's own code says it no longer knows the device; a proxy's 401 does not.
        catch (ApiFailure f) when (f.SignedOut)
        {
            ForgetToken();
            EndSession(wipe: true, flush: false);
            ShowSignIn(endpoint);
            return;
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            EndSession();
            Mismatch = await MismatchAsync(e, signedIn.Endpoint, cancel);
            Phase = Mismatch is null ? Phase.Unreachable : Phase.Mismatched;
            return;
        }
        features = new ServerFeatures((await health ?? Known(signedIn.Endpoint))?.Features);
        await EnterAsync(fresh, launching: true, [], cancel);
    }

    /// <summary>
    /// A launch whose replica was dropped at open as outdated waits for its snapshot before any screen
    /// reads the replica. A refusal, as a device locked at Who's watching, or a server that no longer
    /// syncs with this build lets it go on with no replica, as after a sign-in. False holds the launch
    /// at Unreachable, <see cref="LibraryHeld"/>, while the server can't be reached; Retry waits again.
    /// </summary>
    private async Task<bool> UpdateLibraryAsync(ServerConnection signedIn)
    {
        var opened = sync!;
        if (!(opened.Outdated || LibraryHeld) || !opened.Replica.IsEmpty)
        {
            LibraryHeld = false;
            return true;
        }
        Launching.Begin(LaunchStage.Updating);
        try
        {
            await opened.Engine.CatchUpAsync();
        }
        catch (Exception e) when (opened.Replica.IsEmpty && e is not ApiFailure { Status: < 500 })
        {
            if (signedIn != connection) return false;
            EndSession();
            LibraryHeld = true;
            Phase = Phase.Unreachable;
            return false;
        }
        catch (Exception)
        {
            // Goes on with no replica, which the follow loop tries again for.
        }
        LibraryHeld = false;
        return signedIn == connection;
    }

    /// <summary>
    /// The server's Me after a launch entered on the kept one. What shows goes on with it while the
    /// profile browsing is still active and unlocked here; otherwise the launch goes as it would have.
    /// A server that does not answer leaves the kept one, a pick made meanwhile stands, and a refusal
    /// is handled as it is raised.
    /// </summary>
    private async Task RefreshAsync(ServerConnection signedIn)
    {
        var (shown, profile) = (Phase, browsing);
        Me? fresh;
        try
        {
            fresh = await signedIn.Api.Me.GetAsync();
        }
        catch (Exception)
        {
            return;
        }
        if (signedIn != connection || Phase != shown || browsing != profile || Readable(fresh) is not { } readable) return;
        if (shown == Phase.Ready && (readable.Locked == true || readable.ActiveProfileId != profile || Pickable(readable).All(p => p.Id != profile)))
        {
            Launching.Start();
            Phase = Phase.Starting;
            await EnterAsync(readable, launching: true, [], default);
            return;
        }
        // Who's watching locked this device as it showed.
        if (shown == Phase.Who) readable.Locked = true;
        me = readable;
        KeepMe();
        KeepKey(readable);
        if (SignedIn is { } browsingNow) browsingNow.Me = readable;
    }

    /// <summary>The app came to the foreground or went to the background: live updates and polls run only in the foreground.</summary>
    public void SetForeground(bool shown)
    {
        foreground = shown;
        UpdateLifecycle();
        if (shown) _ = RecheckPublicAsync();
    }

    /// <summary>
    /// Signs out here at once; the replica goes once unsent actions have had their last flush, and
    /// telling the server waits on a server that may not answer. Keeps the server.
    /// </summary>
    [RelayCommand]
    public async Task SignOutAsync()
    {
        var signedIn = connection;
        var endpoint = SignedInAt();
        connection = null;
        EndSession(wipe: true);
        ForgetToken();
        if (endpoint is not null && Secure(endpoint)) ShowSignIn(endpoint);
        else ShowServer();
        // The last flush needs the token the server is about to forget.
        await ending;
        await TellSignedOutAsync(signedIn);
    }

    /// <summary>
    /// Troubleshooting's Reset: everything this device keeps goes, preferences and unsent actions
    /// included, and it signs out to its first run, asking for a server.
    /// </summary>
    public async Task ResetAsync()
    {
        var signedIn = connection;
        connection = null;
        EndSession(wipe: true, flush: false);
        Store.Clear();
        Reporter.Forget();
        ServerName = SessionText.ProductName;
        ShowServer("");
        await TellSignedOutAsync(signedIn);
    }

    /// <summary>
    /// Troubleshooting's Clear cached data: the replica, its unsent actions and the artwork kept go,
    /// and browsing opens again, on Home, once the server's snapshot is in or could not be had, which
    /// the follow loop then tries again for. The sign-in, the profile browsing and preferences stay,
    /// and the downloads unless Clear all local data asks for them too.
    /// </summary>
    public async Task ClearCachedAsync(bool downloads = false)
    {
        if (Phase != Phase.Ready || connection is not { } signedIn) return;
        if (downloads) EndDownloads(wipe: true);
        Launching.Start(LaunchStage.Updating);
        Launching.Begin(LaunchStage.Updating);
        Phase = Phase.Starting;
        if (!await OpenSyncAsync(signedIn, fresh: true)) return;
        // The kept Me went with the replica.
        KeepMe();
        try
        {
            await sync!.Engine.CatchUpAsync();
        }
        catch (Exception)
        {
            // Browsing opens on the empty replica.
        }
        if (signedIn == connection && me is not null) ShowReady();
    }

    private async Task TellSignedOutAsync(ServerConnection? signedIn)
    {
        if (signedIn is null) return;
        try
        {
            await Within(TimeSpan.FromSeconds(10), c => signedIn.Api.Auth.SignOut.PostAsync(cancellationToken: c), default);
        }
        catch (Exception)
        {
            // The token is forgotten here either way; the server drops it unused.
        }
        finally
        {
            signedIn.Dispose();
        }
    }

    /// <summary>
    /// Holds a rabbit-ears:// link until a profile is browsing. At Who's watching the profile it names is picked when it
    /// has no PIN. Anything not one of ours is ignored.
    /// </summary>
    public async Task OpenAsync(string? uri)
    {
        if (DeepLink.Parse(uri) is not { } link) return;
        PendingLink = link;
        if (Phase == Phase.Who) await ChooseLinkedAsync(default);
    }

    /// <summary>The held link, spent, once a profile is browsing; a link for another profile goes under this one.</summary>
    public DeepLink? TakeLink()
    {
        if (Phase != Phase.Ready || PendingLink is not { } link) return null;
        PendingLink = null;
        return link;
    }

    /// <summary>Browses as the profile a held link names, when it is here and has no PIN; false leaves Who's watching to show.</summary>
    private async Task<bool> ChooseLinkedAsync(CancellationToken cancel)
    {
        if (PendingLink?.Profile(Profiles) is not { } profile) return false;
        Launching.Begin(LaunchStage.Profile);
        try
        {
            await ChooseAsync(profile, null, cancel);
            return Phase == Phase.Ready;
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            if (e is not (ApiFailure or HttpRequestException or TimeoutException or Shown)) Reporter.Report("link", e);
            return false;
        }
    }

    /// <summary>Holds this device at Who's watching for another profile to be picked.</summary>
    [RelayCommand]
    public void SwitchProfile()
    {
        if (me is null || connection is null) return;
        ShowWho(null);
    }

    /// <summary>The device household renamed, as renameHousehold answered it: replaced in Me, which every screen following <see cref="SignedIn.MeChanged"/> takes.</summary>
    internal void UpdateHousehold(Household household)
    {
        if (me is null || SignedIn is not { } signedIn) return;
        me.Household = household;
        KeepMe();
        signedIn.Me = me;
    }

    /// <summary>
    /// The visiting adult browsing leaves the device household. The server signs out their own
    /// devices there, so this one signs out when it is theirs; another goes back to Who's watching.
    /// </summary>
    internal async Task LeaveHouseholdAsync()
    {
        if (SignedIn is not { } signedIn || connection is not { } from) return;
        var visitor = signedIn.ProfileId;
        await signedIn.Api.Profiles[visitor].DeleteAsync();
        if (visitor == me?.Account?.Id)
        {
            await SignOutAsync();
            return;
        }
        try
        {
            if (Readable(await from.Api.Me.GetAsync()) is { } fresh && from == connection)
            {
                me = fresh;
                KeepMe();
            }
        }
        catch (Exception)
        {
            // Who's watching shows what Me last said; the server refuses the profile that left.
        }
        if (from == connection && me is not null) ShowWho(null);
    }

    /// <summary>
    /// Switches the server's active profile on this device and starts browsing as it; the server
    /// checks the PIN. Offline, a profile the replica says has no PIN is switched to here alone, and
    /// the server told once it answers; any other throws <see cref="Shown"/>.
    /// </summary>
    internal async Task ChooseAsync(Account profile, string? pin, CancellationToken cancel)
    {
        var signedIn = connection ?? throw new InvalidOperationException("Not signed in.");
        var id = profile.Id!.Value;
        // Who's watching shows before its lock is answered; a lock the server took after this unlock would undo it.
        await locking;
        var alone = false;
        try
        {
            await UnlockAsync(signedIn, id, pin, cancel);
        }
        catch (Exception e) when (Unanswered(e) && !cancel.IsCancellationRequested)
        {
            if (!await NoPinAsync(id)) throw new Shown(CantReach);
            alone = true;
        }
        if (signedIn != connection || me is null) return;
        me.ActiveProfileId = id;
        me.Locked = false;
        KeepMe();
        Memory = Memory with { LastProfileId = id };
        ShowReady();
        switchedOffline = alone;
    }

    /// <summary>
    /// The server refuses a PIN profile's queued actions once another is active, so they go first;
    /// left unsent, the unlock is not sent either and fails as no answer.
    /// </summary>
    private async Task UnlockAsync(ServerConnection signedIn, Guid id, string? pin, CancellationToken cancel)
    {
        if (sync is { } opened && !opened.Replica.IsEmpty && await opened.Queue.FlushAsync() == FlushResult.Offline)
            throw new HttpRequestException(HttpRequestError.ConnectionError, "Actions wait unsent.");
        await signedIn.Api.Profiles[id].Unlock.PostAsync(new UnlockRequest { Pin = pin }, cancellationToken: cancel);
    }

    /// <summary>No answer came, as opposed to the server refusing.</summary>
    private static bool Unanswered(Exception e) => e is HttpRequestException or TimeoutException or OperationCanceledException;

    /// <summary>Whether the replica says the profile has no PIN; not without a replica, nor without the profile in it.</summary>
    private async Task<bool> NoPinAsync(Guid id)
    {
        if (sync is not { } opened) return false;
        try
        {
            return await opened.Replica.ReadAsync(db => db.Long("SELECT has_pin FROM account WHERE id = ?1", Sql.Bytes(id))) == 0;
        }
        catch (Exception e) when (e is ReplicaException or SqliteException)
        {
            return false;
        }
    }

    /// <summary>Tells the server of a switch made offline, once; see <see cref="UnlockSwitchedAsync"/>.</summary>
    private void TellSwitched()
    {
        if (switchedOffline && telling.IsCompleted) telling = UnlockSwitchedAsync();
    }

    /// <summary>
    /// Makes the profile switched to offline the server's active one. Still unanswered, the next
    /// answer tries again; a profile the server no longer unlocks here goes back to Who's watching.
    /// </summary>
    private async Task UnlockSwitchedAsync()
    {
        if (connection is not { } signedIn || browsing is not { } id) return;
        try
        {
            await UnlockAsync(signedIn, id, null, default);
        }
        catch (Exception e) when (Unanswered(e))
        {
            return;
        }
        catch (Exception)
        {
            if (signedIn == connection && switchedOffline && browsing == id) LockedOut();
            return;
        }
        if (signedIn != connection || browsing != id) return;
        switchedOffline = false;
        sync?.Engine.Wake();
    }

    /// <summary>Puts this device in a household; the first of them, the adult's own, is where it starts.</summary>
    internal async Task ChooseHouseholdAsync(Guid id, bool own, CancellationToken cancel)
    {
        var signedIn = connection ?? throw new InvalidOperationException("Not signed in.");
        if (!own)
        {
            // What is unsent belongs to the household the device is leaving.
            if (sync is { } opened && !opened.Replica.IsEmpty && await opened.Queue.FlushAsync() != FlushResult.Done)
                throw new Shown("Changes made here haven’t reached the server yet. Try again once it’s back.");
            await signedIn.Api.Me.Household.PutAsync(new DeviceHouseholdInput { HouseholdId = id }, cancellationToken: cancel);
            var fresh = await signedIn.Api.Me.GetAsync(cancellationToken: cancel);
            if (signedIn != connection) return;
            if (Readable(fresh) is null) throw new Shown("The server’s answer couldn’t be read. Try again.");
            me = fresh;
            KeepMe();
            // The replica was the household left's.
            _ = sync?.Engine.ResetAsync();
        }
        if (await ChooseLinkedAsync(cancel)) return;
        ShowWho(null);
    }

    /// <summary>A launch, unlike a sign-in, may continue as the remembered profile.</summary>
    private async Task EnterAsync(Me? fresh, bool launching, IReadOnlyList<HouseholdChoice> households, CancellationToken cancel)
    {
        if (Readable(fresh) is not { } readable)
        {
            var endpoint = connection!.Endpoint;
            EndSession();
            Mismatch = VersionMismatch.For(endpoint.Display, Known(endpoint)?.Version);
            Phase = Phase.Mismatched;
            return;
        }
        if (sync is { } replicated) await ProfileSettings.LayOverAsync(readable, replicated.Replica);
        me = readable;
        KeepMe();
        Store.Set(IdSetting, readable.ServerKey?.ServerId?.ToString());
        Store.Set(KeySetting, Pin(readable));
        KeepKey(readable);
        var choices = households.Where(h => h.Id is not null).ToList();
        if (choices.Count > 1)
        {
            Household = new HouseholdViewModel(this, choices);
            Phase = Phase.Household;
            return;
        }
        if (await ChooseLinkedAsync(cancel)) return;
        if (launching && await ResumeAsync(cancel)) return;
        ShowWho(pinPrompt);
        await locking;
    }

    private Account? pinPrompt;

    /// <summary>
    /// Browses as the profile last picked here when this adult remembers it. A PIN is skipped only
    /// while the server still has that profile unlocked on this device; otherwise Who's watching asks for it.
    /// </summary>
    private async Task<bool> ResumeAsync(CancellationToken cancel)
    {
        pinPrompt = null;
        var memory = Memory;
        if (!memory.Remember || Profiles.FirstOrDefault(p => p.Id == memory.LastProfileId) is not { } profile) return false;
        var hasPin = profile.HasPin == true;
        if (hasPin && !memory.SkipPin)
        {
            pinPrompt = profile;
            return false;
        }
        if (me!.Locked != true && me.ActiveProfileId == profile.Id)
        {
            ShowReady();
            return true;
        }
        if (hasPin)
        {
            pinPrompt = profile;
            return false;
        }
        Launching.Begin(LaunchStage.Profile);
        try
        {
            await ChooseAsync(profile, null, cancel);
            return Phase == Phase.Ready;
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            if (e is not (ApiFailure or HttpRequestException or TimeoutException or Shown)) Reporter.Report("launch", e);
            return false;
        }
    }

    /// <summary>A Me this build can work with: an account and at least one profile it can read. Profiles left out are reported.</summary>
    private Me? Readable(Me? fresh)
    {
        if (fresh?.Account?.Id is null) return null;
        var unread = fresh.Profiles?.Count(p => p.Id is null || string.IsNullOrEmpty(p.Name)) ?? 0;
        if (unread > 0) Reporter.Report("getMe", $"{unread} profile(s) had no id or name.");
        return fresh.Profiles?.Any(p => p.Id is not null && !string.IsNullOrEmpty(p.Name)) == true ? fresh : null;
    }

    internal void ShowServer(string? address = null)
    {
        Server.Address = address ?? StoredEndpoint()?.Display ?? Server.Address;
        Phase = Phase.Server;
    }

    internal void ShowUnencrypted() => Phase = Phase.Unencrypted;

    /// <summary>The sign-in for a checked server: the TV link code on the Xbox, email and password on the desktop.</summary>
    internal void ShowSignIn(ServerEndpoint endpoint)
    {
        if (Client.Name == ClientName.Xbox) ShowLink(endpoint);
        else ShowPassword(endpoint);
    }

    internal void ShowPassword(ServerEndpoint endpoint)
    {
        // The desktop's sign-in keeps the server in an editable field, which a sign-in waits on being checked.
        Server.Address = endpoint.Display;
        SignIn = new SignInViewModel(this, endpoint);
        _ = SignIn.LearnAsync();
        Phase = Phase.SignIn;
    }

    internal void ShowLink(ServerEndpoint endpoint)
    {
        Link?.Stop();
        Link = new LinkViewModel(this, endpoint);
        Phase = Phase.Link;
        // Already at Link, as after Change server, the new one starts here.
        UpdateLifecycle();
    }

    /// <param name="typed">A code not looked up, kept in the field, as after the server field is changed.</param>
    internal void ShowJoin(ServerEndpoint endpoint, string? code, string? typed = null)
    {
        Server.Address = endpoint.Display;
        Join = new JoinViewModel(this, endpoint, code ?? typed);
        Phase = Phase.Join;
        if (code is not null) _ = Join.LookUpCommand.ExecuteAsync(null);
    }

    private void ShowWho(Account? prompt)
    {
        pinPrompt = null;
        switchedOffline = false;
        SignedIn = null;
        // People show as to the profile the server has active until one is picked.
        if (sync is not null) sync.Replica.Viewer = me?.ActiveProfileId;
        Who = new WhoViewModel(this, prompt);
        Phase = Phase.Who;
        if (me?.Locked != true) locking = LockAsync();
    }

    /// <summary>
    /// Holds this device at Who's watching on the server; a server that does not answer leaves it as
    /// it was. The kept Me is locked first, so a launch that can't reach the server opens here too.
    /// </summary>
    private async Task LockAsync()
    {
        if (connection is not { } signedIn) return;
        if (me is not null)
        {
            me.Locked = true;
            KeepMe();
        }
        try
        {
            // The server refuses a PIN profile's queued actions once the device is locked, so they go first.
            if (sync is { } opened && !opened.Replica.IsEmpty) await opened.Queue.FlushAsync();
            await Within(TimeSpan.FromSeconds(10), c => signedIn.Api.Me.Lock.PostAsync(cancellationToken: c), default);
        }
        catch (Exception)
        {
            // The unlock that follows makes the server's active profile the one picked either way.
        }
    }

    /// <summary>The server answered device_locked, so a profile must be picked again.</summary>
    private void LockedOut()
    {
        if (me is null) return;
        me.Locked = true;
        KeepMe();
        ShowWho(null);
    }

    private void ShowReady()
    {
        var id = me!.ActiveProfileId;
        if (browsing != id) live!.Reset();
        browsing = id;
        sync!.Replica.Viewer = id;
        SignedIn = new SignedIn
        {
            Server = connection!,
            Sync = sync,
            Features = features,
            Me = me,
            Live = live!,
            Navigator = new Navigator(),
            Store = Store,
            Time = Time,
            Reporter = Reporter,
            Identity = Identity,
            Downloads = Downloads,
            ServerZone = KeptZone(),
            Launching = Launching,
        };
        Downloads?.Attach(SignedIn);
        Who = null;
        Household = null;
        Phase = Phase.Ready;
        // The shell is up to show them.
        List<string> lines = [.. unsaid];
        unsaid.Clear();
        foreach (var line in lines) Said?.Invoke(line);
    }

    /// <summary>Says line over the shell, or once a profile is browsing.</summary>
    private void Say(string line)
    {
        if (Phase == Phase.Ready) Said?.Invoke(line);
        else unsaid.Add(line);
    }

    private ServerConnection Connect(ServerEndpoint endpoint, string token)
    {
        var signedIn = new ServerConnection(endpoint, Client, token, transport);
        signedIn.Refused += failure => Refused(signedIn, failure);
        signedIn.ReachedChanged += () => Reached(signedIn);
        signedIn.Lost = (from, cancel) => LostAsync(signedIn, from, cancel);
        signedIn.Proves = ProvesAsync;
        connection = signedIn;
        live = new LiveEvents(signedIn.Api, Time);
        live.On(EventKind.Household, e => _ = RereadAsync());
        return signedIn;
    }

    /// <summary>The server's word on a request made while signed in: a sign-out, a lock elsewhere, or this build too old.</summary>
    private void Refused(ServerConnection from, ApiFailure failure)
    {
        if (from != connection || Phase is not (Phase.Household or Phase.Who or Phase.Ready)) return;
        if (failure.SignedOut)
        {
            ForgetToken();
            EndSession(wipe: true, flush: false);
            ShowSignIn(SignedInAt() ?? from.Endpoint);
        }
        else if (failure.ClientTooOld)
        {
            Mismatch = VersionMismatch.ClientBehind(from.Endpoint.Display);
            Phase = Phase.Mismatched;
        }
        else if (failure.DeviceLocked && Phase != Phase.Who && me is not null)
        {
            // A switch made offline leaves the server locked until it hears of it.
            if (switchedOffline) TellSwitched();
            else LockedOut();
        }
    }

    /// <summary>The server answers again: a switch made offline is told, and the replica catches up at once.</summary>
    private void Reached(ServerConnection from)
    {
        if (from != connection || from.Reached != true) return;
        TellSwitched();
        sync?.Engine.Wake();
    }

    /// <summary>
    /// A household live event, or a save of this device's own: Me read again, and laid over the
    /// replica's profile settings, which hold the changes not yet sent. A server that does not
    /// answer leaves Me as it is, so the settings show alone. The profile browsing goes on with it
    /// while the server still has it active and unlocked here; otherwise Who's watching shows.
    /// </summary>
    internal async Task RereadAsync()
    {
        if (Phase != Phase.Ready || connection is not { } signedIn || sync is not { } replicated) return;
        TellSwitched();
        await telling;
        Me? fresh;
        try
        {
            fresh = await signedIn.Api.Me.GetAsync();
        }
        catch (Exception)
        {
            // A refusal is handled as it is raised; anything else keeps what is shown.
            fresh = me;
        }
        if (signedIn != connection || Phase != Phase.Ready || Readable(fresh) is not { } readable) return;
        await ProfileSettings.LayOverAsync(readable, replicated.Replica);
        if (signedIn != connection || Phase != Phase.Ready) return;
        me = readable;
        KeepMe();
        KeepKey(readable);
        if (readable.Locked == true || readable.ActiveProfileId != browsing || Profiles.All(p => p.Id != browsing))
        {
            ShowWho(null);
            return;
        }
        SignedIn!.Me = readable;
    }

    private void UpdateLifecycle()
    {
        if (Phase == Phase.Ready && foreground)
        {
            live?.Start();
            sync?.Start();
        }
        else
        {
            live?.Stop();
            sync?.Stop();
        }
        if (Phase == Phase.Link && foreground) Link?.Start();
        else Link?.Stop();
        if (Phase == Phase.Server && foreground) Server.StartBrowsing();
        else Server.StopBrowsing();
        // A report waits for a profile to act as.
        if (Phase == Phase.Ready && connection is { } signedIn) Reporter.Connect(signedIn.Api);
        else Reporter.Disconnect();
    }

    partial void OnPhaseChanged(Phase value)
    {
        if (value == Phase.Ready) Launching.Browse();
        else if (value != Phase.Starting) Launching.HandOff();
        UpdateLifecycle();
    }

    /// <summary>
    /// Opens the replica for signedIn, once the last session has ended, off the UI's thread: its
    /// check and first catch-up run behind. fresh, for a sign-in, starts from no replica. False when
    /// signedIn stopped being this device's session meanwhile. The server's refusal of the token
    /// signs out through <see cref="Refused"/>, so the engine's own sign-out does nothing.
    /// </summary>
    private async Task<bool> OpenSyncAsync(ServerConnection signedIn, bool fresh)
    {
        if (fresh) EndSync(wipe: true, flush: false);
        await ending;
        var opened = await SyncSession.OpenAsync(ReplicaFolder, signedIn, Reporter, signOut: () => Task.CompletedTask, Time, () => features);
        if (signedIn != connection)
        {
            await opened.EndAsync(wipe: false);
            return false;
        }
        sync = opened;
        opened.Said += line =>
        {
            if (opened == sync) Say(line);
        };
        if (opened.Replica.LostActions) Say("Some changes made offline were lost.");
        return true;
    }

    private string? KeptMeKey => StoredEndpoint() is { } stored ? $"me {stored.BaseUri}" : null;

    /// <summary>Me as it is now, kept with the replica for the next launch to open on before the server answers.</summary>
    private void KeepMe()
    {
        if (me is null || sync is null || KeptMeKey is not { } key || Store.GetSecret(TokenSecret) is null) return;
        using var writer = new JsonSerializationWriter();
        writer.WriteObjectValue(null, me);
        using var content = writer.GetSerializedContent();
        using var json = new MemoryStream();
        content.CopyTo(json);
        sync.Replica.Keep(key, json.ToArray());
    }

    /// <summary>The Me the last launch kept for this server, read off the UI's thread; null when none this build can use.</summary>
    private async Task<Me?> KeptMeAsync()
    {
        if (sync is not { } opened || KeptMeKey is not { } key) return null;
        var kept = await Task.Run(() =>
        {
            if (opened.Replica.Kept(key) is not { } json) return null;
            try
            {
                using var document = JsonDocument.Parse(json);
                return new JsonParseNode(document.RootElement).GetObjectValue(Me.CreateFromDiscriminatorValue);
            }
            catch (JsonException)
            {
                return null;
            }
        });
        return Readable(kept);
    }

    /// <summary>
    /// Ends the sync session in the background, as <see cref="SyncSession.EndAsync"/>; a wipe with
    /// none open deletes what the last one kept.
    /// </summary>
    private void EndSync(bool wipe, bool flush = true)
    {
        var ended = sync;
        sync = null;
        if (wipe)
        {
            unsaid.Clear();
            LibraryHeld = false;
        }
        if (ended is null && !wipe) return;
        var before = ending;
        // Begun here, so nothing more of it is sent once asked to end; it opened after the last ending.
        var end = ended?.EndAsync(wipe, flush);
        ending = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);
            try
            {
                if (end is not null) await end.ConfigureAwait(false);
                else new Replica(ReplicaFolder, Time).Wipe();
            }
            catch (Exception e)
            {
                Reporter.Report("sync.end", e.Message, e.ToString());
            }
        });
    }

    /// <summary>
    /// Stops the downloads' work in flight and, with wipe, deletes every download, as part of what
    /// is ending, which a session opening next waits out.
    /// </summary>
    private void EndDownloads(bool wipe)
    {
        if (Downloads is not { } downloads) return;
        var ended = wipe ? downloads.WipeAsync() : downloads.DetachAsync();
        var before = ending;
        ending = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);
            try
            {
                await ended.ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Reporter.Report("downloads.end", e.Message, e.ToString());
            }
        });
    }

    /// <summary>
    /// Drops the signed-in state here; the stored server and token stay unless forgotten. wipe, for
    /// a sign-out, deletes the replica, giving unsent actions their last flush unless not to flush
    /// through a connection the caller took away first.
    /// </summary>
    private void EndSession(bool wipe = false, bool flush = true)
    {
        EndDownloads(wipe);
        EndSync(wipe, flush);
        live?.Reset();
        live = null;
        connection?.Dispose();
        connection = null;
        me = null;
        browsing = null;
        pinPrompt = null;
        locking = Task.CompletedTask;
        switchedOffline = false;
        telling = Task.CompletedTask;
        searching = null;
        proofs.Clear();
        restUntil = default;
        fruitless = 0;
        features = ServerFeatures.None;
        SignedIn = null;
        Who = null;
        Household = null;
        Reporter.Disconnect();
    }

    /// <summary>The zone the server last named, else this device's.</summary>
    private TimeZoneInfo KeptZone() =>
        TimeZoneInfo.TryFindSystemTimeZoneById(Store.Get(ZoneSetting) ?? "", out var zone) ? zone : Time.LocalTimeZone;

    private void ForgetToken() => Store.SetSecret(TokenSecret, null);

    private ServerEndpoint? StoredEndpoint() =>
        Uri.TryCreate(Store.Get(ServerSetting), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? new ServerEndpoint(uri, Store.Get(PinSetting))
            : null;
}
