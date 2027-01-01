using System.Security.Authentication;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Session;

/// <summary>A failure as the page shows it, in its own words.</summary>
internal sealed class Shown(string message, bool retryable = false) : Exception(message)
{
    public bool Retryable { get; } = retryable;
}

/// <summary>Finding the server, signing in at it and keeping its key.</summary>
public sealed partial class AppSession
{
    /// <summary>How long a check waits on an address before it counts as not answering.</summary>
    internal static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);

    /// <summary>How long no search for a lost server starts after the first that found nothing.</summary>
    internal static readonly TimeSpan Rest = TimeSpan.FromSeconds(15);

    internal static readonly TimeSpan LongestRest = TimeSpan.FromMinutes(2);

    private readonly Dictionary<Uri, Health> healths = [];

    /// <summary>By base: whether its Health proves the server, under way or as answered, and when it was asked.</summary>
    private readonly Dictionary<Uri, (Task<bool> Check, DateTimeOffset At)> proofs = [];
    private Task<bool>? searching;
    private DateTimeOffset restUntil;
    private int fruitless;
    private bool rechecking;

    /// <summary>
    /// Where the server at a typed, pasted or found address answers, having sent it nothing but
    /// requests for its Health. https with the system's trust is asked first. Without an answer
    /// there, a TLS handshake at the host and the server's port pins whatever key it presents, and
    /// Health must then answer with that key. Only when no handshake completes is a host on the
    /// local network asked over plain http, unless this device last signed in to it securely; one
    /// that answers there and names an https public address is reached there once its own Health
    /// answers over it. Throws <see cref="Shown"/> with why https failed.
    /// </summary>
    internal async Task<ServerEndpoint> CheckAsync(ServerEndpoint secure, CancellationToken cancel)
    {
        try
        {
            await HealthAsync(secure, cancel);
            return secure;
        }
        catch (Shown failed) when (failed.Message != NotFound(secure.Display))
        {
            if (await TrustOnFirstUseAsync(secure.Plain, cancel) is { } pinned) return pinned;
            var securely = StoredEndpoint() is { Encrypted: true } stored && stored.BaseUri.Host == secure.BaseUri.Host;
            if (!secure.IsLocalNetwork || securely) throw;
            try
            {
                await HealthAsync(secure.Plain, cancel);
            }
            catch (Shown)
            {
                throw failed;
            }
            return await VerifiedPublicAsync(secure.Plain, cancel) ?? secure.Plain;
        }
    }

    /// <summary>
    /// Plain http is for a server on the local network the person agreed to; anywhere else the
    /// password and token would cross the network in the clear.
    /// </summary>
    internal bool Secure(ServerEndpoint endpoint) =>
        endpoint.Encrypted || (endpoint.IsLocalNetwork && Agreed().Contains(endpoint.BaseUri.ToString()));

    /// <summary>The person's yes to plain http at endpoint, kept from then on.</summary>
    internal void AgreePlain(ServerEndpoint endpoint) =>
        Store.Set(PlainSetting, string.Join('\n', Agreed().Append(endpoint.BaseUri.ToString()).Distinct()));

    private string[] Agreed() => Store.Get(PlainSetting)?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [];

    /// <summary>A connection without a token, for a request that carries a password or a code, only to a secure server.</summary>
    internal ServerConnection Anonymous(ServerEndpoint endpoint) =>
        Secure(endpoint) ? new ServerConnection(endpoint, Client, null, transport) : throw new Shown("This connection isn’t encrypted.");

    /// <summary>The server's Health as last read this launch.</summary>
    internal Health? Known(ServerEndpoint endpoint) => healths.GetValueOrDefault(endpoint.BaseUri);

    /// <summary>The server's name as it last said, else the product's.</summary>
    internal string NameOf(ServerEndpoint endpoint) =>
        Known(endpoint)?.ServerName is { } name && !string.IsNullOrWhiteSpace(name) ? name
        : endpoint == StoredEndpoint() ? Store.Get(NameSetting) ?? SessionText.ProductName
        : SessionText.ProductName;

    /// <summary>The server's version as last read, here or on an earlier launch, for what a page shows, never for a decision.</summary>
    internal string? VersionOf(ServerEndpoint endpoint) =>
        Known(endpoint)?.Version ?? (endpoint == StoredEndpoint() ? Store.Get(VersionSetting) : null);

    /// <summary>Health, or null when none comes: for what a page shows of the server, never for a decision.</summary>
    internal async Task<Health?> LearnAsync(ServerEndpoint endpoint, CancellationToken cancel = default)
    {
        try
        {
            return await HealthAsync(endpoint, cancel);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// What a sign-in, invite or link answered becomes this device's session. The key a first
    /// handshake was trusted with must be the one the server says it has, else the token is signed
    /// out; a token the store does not keep is signed out too, as the next launch would find none.
    /// </summary>
    internal async Task AdoptAsync(ServerEndpoint endpoint, SignInResult? result, IReadOnlyList<HouseholdChoice>? households, CancellationToken cancel)
    {
        if (result?.Token is not { Length: > 0 } token || result.Me is not { } fresh) throw new InvalidDataException("The sign-in answer could not be read.");
        if (endpoint.Pin is { } pin && Pin(fresh) != pin)
        {
            await SignOutQuietlyAsync(endpoint, token);
            throw new Shown($"{endpoint.Display} couldn’t prove it’s the server this device first reached, so the sign-in wasn’t kept.");
        }
        Store.Set(ServerSetting, endpoint.BaseUri.ToString());
        Store.Set(PinSetting, endpoint.Pin);
        Store.Set(NameSetting, Known(endpoint)?.ServerName);
        Store.Set(VersionSetting, Known(endpoint)?.Version);
        Store.Set(FeaturesSetting, Known(endpoint)?.Features is { } named ? string.Join(' ', named) : null);
        Store.Set(AddressSetting, null);
        Store.SetSecret(TokenSecret, token);
        if (Store.GetSecret(TokenSecret) != token)
        {
            await SignOutQuietlyAsync(endpoint, token);
            throw new Shown("This device couldn’t keep the sign-in. Try again.");
        }
        EndSession();
        ServerName = NameOf(endpoint);
        var signedIn = Connect(endpoint, token);
        // The sync's first catch-up carries the token as the replica opens.
        KeepKey(fresh);
        if (!await OpenSyncAsync(signedIn, fresh: true)) return;
        features = new ServerFeatures(Known(endpoint)?.Features);
        await EnterAsync(fresh, launching: false, households ?? [], cancel);
    }

    /// <summary>
    /// What a failed request at endpoint shows: a refusal in the server's own words, else the
    /// mismatch its Health names, else why it did not answer.
    /// </summary>
    internal async Task<string> ExplainAsync(Exception e, ServerEndpoint endpoint, CancellationToken cancel)
    {
        if (e is Shown) return e.Message;
        if (e is ApiFailure { Status: 429 } many) return SessionText.TooMany(many);
        if (e is ApiFailure { ClientTooOld: false, Code: not null } own && own.Status < 500 && own.Code != "internal") return own.Message;
        return (await MismatchAsync(e, endpoint, cancel))?.ToString() ?? ScreenViewModel.Describe(e);
    }

    /// <summary>
    /// The mismatch a failure at endpoint means: this build refused as too old, or the server's own
    /// error or an unreadable answer from a server whose Health names another version. No answer,
    /// a 5xx, the server's internal error, and a Health that gets no answer are no mismatch.
    /// </summary>
    internal async Task<VersionMismatch?> MismatchAsync(Exception e, ServerEndpoint endpoint, CancellationToken cancel)
    {
        var host = endpoint.Display;
        if (e is ApiFailure { ClientTooOld: true }) return VersionMismatch.ClientBehind(host);
        if (Network(e) || e is ApiFailure f && (f.Status >= 500 || f.Code == "internal")) return null;
        Health? health;
        try
        {
            using var anonymous = new ServerConnection(endpoint, Client, null, transport);
            health = await Within(CheckTimeout, c => anonymous.Api.Health.GetAsync(cancellationToken: c), cancel);
        }
        catch (Exception h) when (!cancel.IsCancellationRequested)
        {
            return h is ApiFailure || Network(h) ? null : VersionMismatch.Differs(host, null);
        }
        return VersionMismatch.For(host, health?.Version);
    }

    /// <summary>Runs call, giving up after limit with a <see cref="TimeoutException"/>.</summary>
    internal async Task<T> Within<T>(TimeSpan limit, Func<CancellationToken, Task<T>> call, CancellationToken cancel)
    {
        using var timeout = new CancellationTokenSource(limit, Time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancel, timeout.Token);
        try
        {
            return await call(either.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancel.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }

    internal Task Within(TimeSpan limit, Func<CancellationToken, Task> call, CancellationToken cancel) =>
        Within(limit, async c =>
        {
            await call(c);
            return true;
        }, cancel);

    /// <summary>
    /// A plain http session moves to TLS with the first key Me names, its agreement no longer
    /// needed: kept for the next launch, and the connection moves now, under a profile browsing too.
    /// </summary>
    private void KeepKey(Me named)
    {
        if (connection is not { Endpoint.Encrypted: false } plain || Pin(named) is not { } pin) return;
        var pinned = plain.Endpoint.Pinned(pin);
        Store.Set(ServerSetting, pinned.BaseUri.ToString());
        Store.Set(PinSetting, pin);
        Store.Set(PlainSetting, string.Join('\n', Agreed().Where(a => a != plain.Endpoint.BaseUri.ToString())));
        if (Known(plain.Endpoint) is { } health) healths[pinned.BaseUri] = health;
        plain.Move(pinned);
    }

    /// <summary>Where a pinned server was last found, else stored.</summary>
    private ServerEndpoint Hinted(ServerEndpoint stored) =>
        stored.Pin is { } pin && Uri.TryCreate(Store.Get(AddressSetting), UriKind.Absolute, out var hint) && hint.Scheme == Uri.UriSchemeHttps
            ? new ServerEndpoint(hint, pin)
            : stored;

    /// <summary>Where a sign-in asks again: the address signed in at, or where its pinned server was last found.</summary>
    private ServerEndpoint? SignedInAt() => StoredEndpoint() is { } stored ? Hinted(stored) : null;

    /// <summary>
    /// A request signed in got no answer at from: true once the connection has moved where the
    /// server proves itself, or already had. Nothing is looked for in the background. A search
    /// under way is joined; after one that found nothing, none starts for a rest that doubles each
    /// time, from <see cref="Rest"/> to <see cref="LongestRest"/>.
    /// </summary>
    private async Task<bool> LostAsync(ServerConnection signedIn, ServerEndpoint from, CancellationToken cancel)
    {
        if (signedIn != connection || !foreground) return false;
        if (signedIn.Endpoint != from) return true;
        if (searching is not { IsCompleted: false })
        {
            if (Time.GetUtcNow() < restUntil) return false;
            searching = SearchAsync(signedIn);
        }
        return await searching.WaitAsync(cancel);
    }

    /// <summary>
    /// Whether Health at endpoint names the server id Me last gave; null, unasked, until that id and
    /// the server's key are known. A verdict stands for <see cref="Rest"/>, and a check under way is joined.
    /// </summary>
    private async Task<bool?> ProvesAsync(ServerEndpoint endpoint, CancellationToken cancel)
    {
        if ((endpoint.Pin ?? Store.Get(KeySetting)) is null || !Guid.TryParse(Store.Get(IdSetting), out var id)) return null;
        if (!proofs.TryGetValue(endpoint.BaseUri, out var proof) || proof.Check.IsCompleted && Time.GetUtcNow() - proof.At >= Rest)
            proofs[endpoint.BaseUri] = proof = (ProvedAsync(endpoint, id, default), Time.GetUtcNow());
        return await proof.Check.WaitAsync(cancel);
    }

    /// <summary>
    /// Moves signedIn where the server answers now: a public server reached on its own network back
    /// to its public address, else the first address on the local network that proves the server.
    /// A server signed in on its own network keeps the address found for the next launch; a public
    /// one is reached there only for now.
    /// </summary>
    private async Task<bool> SearchAsync(ServerConnection signedIn)
    {
        var lost = signedIn.Endpoint;
        var found = await PublicAsync(lost) ?? await RediscoverAsync(lost, default);
        if (signedIn != connection) return false;
        if (found is null)
        {
            fruitless++;
            restUntil = Time.GetUtcNow() + TimeSpan.FromSeconds(Math.Min(LongestRest.TotalSeconds, Rest.TotalSeconds * Math.Pow(2, fruitless - 1)));
            return false;
        }
        fruitless = 0;
        restUntil = default;
        signedIn.Move(found);
        if (StoredEndpoint() is not { Encrypted: true, Pin: null }) Store.Set(AddressSetting, found.BaseUri.ToString());
        return true;
    }

    /// <summary>Back in view, a public server reached on its own network for now goes back to its public address once that proves the server.</summary>
    internal async Task RecheckPublicAsync()
    {
        if (rechecking || connection is not { } signedIn) return;
        rechecking = true;
        try
        {
            if (await PublicAsync(signedIn.Endpoint) is { } home && signedIn == connection) signedIn.Move(home);
        }
        finally
        {
            rechecking = false;
        }
    }

    /// <summary>
    /// The https public address signed in at, trusted as the system trusts it, when the connection
    /// is elsewhere and Health there names the server id Me last gave.
    /// </summary>
    private async Task<ServerEndpoint?> PublicAsync(ServerEndpoint at)
    {
        if (StoredEndpoint() is not { Encrypted: true, Pin: null } home || home == at || !Guid.TryParse(Store.Get(IdSetting), out var id)) return null;
        return await ProvedAsync(home, id, default) ? home : null;
    }

    /// <summary>Whether endpoint's Health names id.</summary>
    private async Task<bool> ProvedAsync(ServerEndpoint endpoint, Guid id, CancellationToken cancel)
    {
        try
        {
            return (await HealthAsync(endpoint, cancel)).ServerId == id;
        }
        catch (Shown)
        {
            return false;
        }
    }

    /// <summary>
    /// The first server discovery finds within <see cref="CheckTimeout"/> whose Health over TLS with
    /// the server's key pinned answers the server id Me last gave: nothing but Health is asked,
    /// without the token and never over plain http. Null without a key, an id or discovery, or when
    /// none proves.
    /// </summary>
    private async Task<ServerEndpoint?> RediscoverAsync(ServerEndpoint lost, CancellationToken cancel)
    {
        if (Discovery is not { } discovery || (lost.Pin ?? Store.Get(KeySetting)) is not { } pin || !Guid.TryParse(Store.Get(IdSetting), out var id)) return null;
        using var limit = new CancellationTokenSource(CheckTimeout, Time);
        using var search = CancellationTokenSource.CreateLinkedTokenSource(cancel, limit.Token);
        try
        {
            await foreach (var found in discovery.BrowseAsync(search.Token))
            {
                if (ServerEndpoint.FromInput(found.Address)?.Pinned(pin) is not { } candidate || candidate.BaseUri == lost.BaseUri) continue;
                if (await ProvedAsync(candidate, id, cancel)) return candidate;
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
        }
        return null;
    }

    /// <summary>Me's key as a pin, when it reads as one.</summary>
    private static string? Pin(Me? me) =>
        me?.ServerKey?.SpkiSha256?.ToLowerInvariant() is { Length: 64 } pin && pin.All(char.IsAsciiHexDigit) ? pin : null;

    /// <summary>plain's host and port over TLS with the key its handshake presents pinned, once Health answers there; null when no handshake completes.</summary>
    private async Task<ServerEndpoint?> TrustOnFirstUseAsync(ServerEndpoint plain, CancellationToken cancel)
    {
        string pin;
        try
        {
            pin = await Within(CheckTimeout, c => Probe(plain.BaseUri.DnsSafeHost, plain.BaseUri.Port, c), cancel);
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            return null;
        }
        var pinned = plain.Pinned(pin);
        await HealthAsync(pinned, cancel);
        return pinned;
    }

    /// <summary>The https public address plain's Health names, once its own Health answers there.</summary>
    private async Task<ServerEndpoint?> VerifiedPublicAsync(ServerEndpoint plain, CancellationToken cancel)
    {
        if (!Uri.TryCreate(Known(plain)?.PublicUrl, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps
            || ServerEndpoint.FromInput(url.ToString()) is not { } candidate) return null;
        try
        {
            await HealthAsync(candidate, cancel);
            return candidate;
        }
        catch (Shown)
        {
            return null;
        }
    }

    /// <summary>endpoint's Health, waiting <see cref="CheckTimeout"/>, kept with the name it gives; throws <see cref="Shown"/> with why none came.</summary>
    private async Task<Health> HealthAsync(ServerEndpoint endpoint, CancellationToken cancel)
    {
        Health? health;
        try
        {
            using var anonymous = new ServerConnection(endpoint, Client, null, transport);
            health = await Within(CheckTimeout, c => anonymous.Api.Health.GetAsync(cancellationToken: c), cancel);
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            throw Unchecked(e, endpoint.Display);
        }
        if (string.IsNullOrEmpty(health?.Version)) throw new Shown(NotRabbitEars(endpoint.Display));
        healths[endpoint.BaseUri] = health;
        if (endpoint == StoredEndpoint())
        {
            Store.Set(VersionSetting, health.Version);
            Store.Set(FeaturesSetting, string.Join(' ', health.Features ?? []));
        }
        if (endpoint == StoredEndpoint() || endpoint == connection?.Endpoint)
        {
            Store.Set(ZoneSetting, health.TimeZone);
            if (SignedIn is { } browsing) browsing.ServerZone = KeptZone();
        }
        if (!string.IsNullOrWhiteSpace(health.ServerName))
        {
            if (endpoint == StoredEndpoint()) Store.Set(NameSetting, health.ServerName);
            if (endpoint == connection?.Endpoint || Phase is Phase.SignIn or Phase.Link or Phase.Join) ServerName = health.ServerName;
        }
        return health;
    }

    private static string NotFound(string host) => $"Can’t find {host}. Check the spelling.";

    private static string NotRabbitEars(string host) => $"Something answered at {host}, but it isn’t a Rabbit Ears server.";

    /// <summary>
    /// Why asking host for its Health failed. A TLS handshake that fails without faulting the
    /// certificate, as TLS spoken to a plain http port, counts as something else answering.
    /// </summary>
    private Shown Unchecked(Exception e, string host) => e switch
    {
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => new(NotFound(host)),
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError, InnerException: AuthenticationException { InnerException: null } } =>
            new($"The security certificate for {host} isn’t valid, so this connection can’t be trusted. Nothing was sent."),
        HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.Unknown } or TimeoutException or OperationCanceledException =>
            new($"{host} isn’t answering. Check that the server is running and that this {(Client.Name == ClientName.Xbox ? "Xbox" : "device")} is online.", retryable: true),
        _ => new(NotRabbitEars(host)),
    };

    private static bool Network(Exception e) => e is HttpRequestException or TimeoutException or OperationCanceledException;

    private async Task SignOutQuietlyAsync(ServerEndpoint endpoint, string token)
    {
        try
        {
            using var signedIn = new ServerConnection(endpoint, Client, token, transport);
            await Within(TimeSpan.FromSeconds(10), c => signedIn.Api.Auth.SignOut.PostAsync(cancellationToken: c), default);
        }
        catch (Exception)
        {
            // The token was never kept; the server drops it unused.
        }
    }
}
