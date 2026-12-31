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
    private readonly HttpClientRequestAdapter adapter;
    private readonly SynchronizationContext? context = SynchronizationContext.Current;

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
        // A Watch together or live-events poll is held for up to 25 s.
        http = new HttpClient(KiotaClientFactory.ChainHandlersCollectionAndGetFirstLink(transport, [.. handlers])!)
        {
            Timeout = TimeSpan.FromSeconds(45),
        };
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

    /// <summary>The device token, sent as the bearer of every request while set.</summary>
    public string? Token { get; set; }

    /// <summary>Raised for every error answer before it throws: a sign-out, a lock or a refusal of this build ends up here.</summary>
    public event Action<ApiFailure>? Refused;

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

    /// <summary>A URL the data carries, made absolute for the platform player, which loads media itself.</summary>
    public Uri MediaUri(string relative) => new(Endpoint.MediaBase, relative);

    public void Dispose() => http.Dispose();

    // Raised on the context the connection was made on, the UI's in the apps.
    private void Report(ApiFailure failure)
    {
        if (context is null) Refused?.Invoke(failure);
        else context.Post(_ => Refused?.Invoke(failure), null);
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
            var response = await base.SendAsync(request, cancel).ConfigureAwait(false);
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
