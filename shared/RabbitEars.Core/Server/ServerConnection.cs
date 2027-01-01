using System.Net;
using System.Net.Http.Headers;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Microsoft.Kiota.Http.HttpClientLibrary.Middleware;
using RabbitEars.Api;

namespace RabbitEars.Core.Server;

/// <summary>
/// The API of one server as this device reaches it: the generated client over an HttpClient that
/// trusts only the endpoint's pinned key when it has one, names the client on every request and
/// carries the device token once signed in. Every error answer throws <see cref="ApiFailure"/>.
/// </summary>
public sealed class ServerConnection : IDisposable
{
    private readonly HttpClient http;
    private readonly HttpClient files;
    private readonly HttpClientRequestAdapter adapter;
    private readonly SynchronizationContext? context = SynchronizationContext.Current;
    private readonly SemaphoreSlim asking = new(1, 1);

    /// <param name="transport">The network, which tests replace; by default a handler that validates the endpoint's pin.</param>
    public ServerConnection(ServerEndpoint endpoint, ClientInfo client, string? token = null, HttpMessageHandler? transport = null)
    {
        Endpoint = endpoint;
        Token = token;
        transport ??= new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            AutomaticDecompression = DecompressionMethods.All,
            // The pin as it is now: a connection that moves validates at its new endpoint.
            SslOptions = { RemoteCertificateValidationCallback = (sender, certificate, chain, errors) => ServerKey.Validation(Endpoint.Pin)(sender, certificate, chain, errors) },
        };
        // Callers retry with their own bounded backoff; Kiota's would wait and retry inside each call.
        var handlers = KiotaClientFactory.CreateDefaultHandlers().Where(h => h is not RetryHandler).ToList();
        handlers.Insert(0, new Identify(this, client));
        handlers.Insert(0, new Refusals(this));
        handlers.Add(new Reroute(this));
        handlers.Insert(0, new Answering(this));
        var first = KiotaClientFactory.ChainHandlersCollectionAndGetFirstLink(transport, [.. handlers])!;
        // A Watch together or live-events poll is held for up to 25 s.
        http = new HttpClient(first)
        {
            Timeout = TimeSpan.FromSeconds(45),
        };
        files = new HttpClient(first, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
        adapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: http)
        {
            BaseUrl = endpoint.ApiBase.ToString(),
        };
        Api = new RabbitEarsApiClient(adapter);
    }

    public ServerEndpoint Endpoint { get; private set; }

    /// <summary>
    /// The same server, reached from now on at to: every request after this goes there, the token
    /// with it, so to must be at least as trusted as where the connection was.
    /// </summary>
    internal void Move(ServerEndpoint to)
    {
        Endpoint = to;
        adapter.BaseUrl = to.ApiBase.ToString();
    }

    public RabbitEarsApiClient Api { get; }

    /// <summary>What sends a request built ahead, as a queued action's.</summary>
    internal HttpClientRequestAdapter Adapter => adapter;

    /// <summary>The device token, sent as the bearer of every request while set.</summary>
    public string? Token { get; set; }

    /// <summary>
    /// Asked, on the context the connection was made on, when a request carrying the token got no
    /// answer at from: true once the connection has moved where the server answers now, where the
    /// request then goes once more. Unset, such a request fails as it came.
    /// </summary>
    internal Func<ServerEndpoint, CancellationToken, Task<bool>>? Lost { get; set; }

    /// <summary>
    /// Asked, as <see cref="Lost"/> is, when a request carrying the token got an answer it can't use
    /// at from: whether Health there proves the server, or null before its id and key are known.
    /// </summary>
    internal Func<ServerEndpoint, CancellationToken, Task<bool?>>? Proves { get; set; }

    /// <summary>Raised for every error answer before it throws: a sign-out, a lock or a refusal of this build ends up here.</summary>
    public event Action<ApiFailure>? Refused;

    /// <summary>
    /// Whether the last request that ended got an answer, the server's or not: null until one has
    /// ended, false while the last got none, as offline. A caller that gave up changes nothing.
    /// </summary>
    public bool? Reached { get; private set; }

    /// <summary>Raised on the context the connection was made on as <see cref="Reached"/> changes.</summary>
    public event Action? ReachedChanged;

    /// <summary>
    /// The bytes at a server-relative URL the data carries, as artwork's: sent as every API request
    /// is, with the token. Throws <see cref="ApiFailure"/> for an error answer.
    /// </summary>
    public async Task<byte[]> GetBytesAsync(string relative, CancellationToken cancel)
    {
        using var response = await http.GetAsync(new Uri(Endpoint.BaseUri, relative), cancel).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// PUTs a file's bytes to a server-relative URL, as an image upload: the operations the generated
    /// client takes only as JSON. Throws <see cref="ApiFailure"/> for an error answer.
    /// </summary>
    public async Task PutBytesAsync(string relative, byte[] body, string contentType, CancellationToken cancel)
    {
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        using var response = await http.PutAsync(new Uri(Endpoint.BaseUri, relative), content, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a request the generated client has no shape for, as a file's transfer: as every API
    /// request is, with the token, but with no time limit but cancel, and answered once its headers
    /// arrive. Throws <see cref="ApiFailure"/> for an error answer.
    /// </summary>
    internal Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
        files.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);

    /// <summary>
    /// Answers requests on the device before any handler sees them, as a kept title's play: given
    /// the request and what sends it on. What it answers never reaches the server and never changes
    /// <see cref="Reached"/>; an error it throws reaches the caller as it is.
    /// </summary>
    internal Func<HttpRequestMessage, Func<Task<HttpResponseMessage>>, CancellationToken, Task<HttpResponseMessage>>? Local { get; set; }

    /// <summary>A URL the data carries, made absolute for the platform player, which loads media itself.</summary>
    public Uri MediaUri(string relative) => new(Endpoint.MediaBase, relative);

    public void Dispose()
    {
        files.Dispose();
        http.Dispose();
    }

    private void Heard(bool reached)
    {
        void Set()
        {
            if (Reached == reached) return;
            Reached = reached;
            ReachedChanged?.Invoke();
        }

        if (context is null) Set();
        else context.Post(_ => Set(), null);
    }

    // Raised on the context the connection was made on, the UI's in the apps.
    private void Report(ApiFailure failure)
    {
        if (context is null) Refused?.Invoke(failure);
        else context.Post(_ => Refused?.Invoke(failure), null);
    }

    private async Task<T> AskAsync<T>(Func<ServerEndpoint, CancellationToken, Task<T>> ask, ServerEndpoint from, CancellationToken cancel)
    {
        if (context is null)
        {
            // One at a time, so the asker's state is never reached from two threads, as a launch's and its sync's would.
            await asking.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                return await ask(from, cancel).ConfigureAwait(false);
            }
            finally
            {
                asking.Release();
            }
        }
        var found = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Post(async _ =>
        {
            try
            {
                found.SetResult(await ask(from, cancel));
            }
            catch (Exception e)
            {
                found.SetException(e);
            }
        }, null);
        return await found.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Last before the network, so what it sends again is the request as every handler made it, and
    /// it sees an error answer before <see cref="Refusals"/> does. No answer, or one that is not the
    /// server's, is lost: only a request to the connection's own origin is sent again, and only
    /// where <see cref="Lost"/> moved the connection. Anything else fails as no answer, as does a
    /// POST something other than the server answered, which may have passed it on. A caller that
    /// gave up is never followed.
    /// </summary>
    private sealed class Reroute(ServerConnection connection) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var from = connection.Endpoint;
            if (connection.Lost is not { } lost || connection.Token is null || !SameOrigin(request.RequestUri!, from.BaseUri))
                return await base.SendAsync(request, cancel).ConfigureAwait(false);
            // A body is read as it is sent; buffered, it can be sent a second time.
            if (request.Content is { } body) await body.LoadIntoBufferAsync(cancel).ConfigureAwait(false);
            var answered = false;
            try
            {
                var answer = await base.SendAsync(request, cancel).ConfigureAwait(false);
                if (await StandsAsync(answer, request, from, cancel).ConfigureAwait(false)) return answer;
                answer.Dispose();
                answered = true;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested)
            {
                if (!await connection.AskAsync(lost, from, cancel).ConfigureAwait(false)) throw;
            }
            if (answered && (!await connection.AskAsync(lost, from, cancel).ConfigureAwait(false) || request.Method == HttpMethod.Post))
                throw new HttpRequestException(HttpRequestError.ConnectionError, $"Something other than the server answered at {from.Display}.");
            var to = connection.Endpoint.BaseUri;
            request.RequestUri = new UriBuilder(request.RequestUri!) { Scheme = to.Scheme, Host = to.Host, Port = to.Port }.Uri;
            return await base.SendAsync(request, cancel).ConfigureAwait(false);
        }

        /// <summary>Whether answer is the server's: one the caller can use, else one at a base whose Health proves the server.</summary>
        private async Task<bool> StandsAsync(HttpResponseMessage answer, HttpRequestMessage request, ServerEndpoint from, CancellationToken cancel) =>
            Usable(answer, request) || cancel.IsCancellationRequested || connection.Proves is not { } proves
            || await connection.AskAsync(proves, from, cancel).ConfigureAwait(false) != false;

        /// <summary>A 2xx whose Content-Type, when it names one, the request's Accept, when it has one, takes; a proxy's or captive portal's page is not.</summary>
        private static bool Usable(HttpResponseMessage answer, HttpRequestMessage request) =>
            answer.IsSuccessStatusCode
            && (answer.Content.Headers.ContentType?.MediaType is not { } type || request.Headers.Accept.Count == 0
                || request.Headers.Accept.Any(range => range.MediaType is "*/*"
                    || string.Equals(range.MediaType, type, StringComparison.OrdinalIgnoreCase)
                    || range.MediaType!.EndsWith("/*", StringComparison.Ordinal) && type.StartsWith(range.MediaType[..^1], StringComparison.OrdinalIgnoreCase)));

        private static bool SameOrigin(Uri a, Uri b) =>
            a.Scheme == b.Scheme && a.Port == b.Port && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class Answering(ServerConnection connection) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            connection.Local is { } local ? local(request, () => base.SendAsync(request, cancel), cancel) : base.SendAsync(request, cancel);
    }

    private sealed class Identify(ServerConnection connection, ClientInfo client) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            request.Headers.Add("X-Client-Name", client.WireName);
            request.Headers.Add("X-Client-Api-Version", ClientInfo.ApiVersion);
            request.Headers.Add("X-Client-Version", client.AppVersion);
            request.Headers.Add("X-Device-Model", client.DeviceModel);
            if (connection.Token is { } token) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return base.SendAsync(request, cancel);
        }
    }

    private sealed class Refusals(ServerConnection connection) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            HttpResponseMessage response;
            try
            {
                response = await base.SendAsync(request, cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !cancel.IsCancellationRequested)
            {
                connection.Heard(false);
                throw;
            }
            connection.Heard(true);
            if (response.IsSuccessStatusCode) return response;
            using (response)
            {
                var body = await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
                var failure = ApiFailure.From((int)response.StatusCode, body, response.Headers.RetryAfter);
                connection.Report(failure);
                throw failure;
            }
        }
    }
}
