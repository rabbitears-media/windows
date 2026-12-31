using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Security.Cryptography;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace RabbitEars.Xbox
{
    /// <summary>
    /// Performs the page's API requests: the server's API answers no origin but
    /// its own, so the page cannot fetch it directly. Each request and response
    /// is carried whole, its body base64 (contract: src/shared/platform/host.ts).
    /// </summary>
    internal sealed class FetchBridge
    {
        // Headers that belong to the body; Content-Length is the body's own.
        private static readonly HashSet<string> ContentHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Content-Type", "Content-Encoding", "Content-Language", "Content-Location",
            "Content-MD5", "Content-Range", "Content-Disposition", "Expires", "Last-Modified",
        };

        // As long as the Apple clients give an API request (apple/api/Sources/RabbitEarsAPI/Connection.swift:118).
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

        private readonly HttpClient client;

        public FetchBridge()
        {
            var filter = new HttpBaseProtocolFilter
            {
                // Never a system sign-in dialog: a 401 goes to the page.
                AllowUI = false,
                // As the page's own cross-origin fetch would: the token travels in headers.
                CookieUsageBehavior = HttpCookieUsageBehavior.NoCookies,
            };
            // The API's answers carry no Cache-Control or validators; a cache answering a read by its
            // own heuristics could show watch states and lists that have since changed.
            filter.CacheControl.ReadBehavior = HttpCacheReadBehavior.MostRecent;
            client = new HttpClient(filter);
            // A proxy or firewall in front of the server may refuse a request without a User-Agent,
            // which Windows.Web.Http does not set itself.
            var v = Package.Current.Id.Version;
            client.DefaultRequestHeaders.UserAgent.TryParseAdd($"RabbitEars/{v.Major}.{v.Minor}.{v.Build}.{v.Revision} (Xbox)");
        }

        /// <summary>The reply to a fetch message: the response, or the error that stopped it.</summary>
        public async Task<JsonObject> Fetch(JsonObject message)
        {
            var reply = new JsonObject();
            reply.SetNamedValue("type", JsonValue.CreateStringValue("fetch"));
            reply.SetNamedValue("id", JsonValue.CreateNumberValue(message.GetNamedNumber("id")));
            try
            {
                using (var timeout = new CancellationTokenSource(RequestTimeout))
                using (var request = Request(message))
                using (var response = await client.SendRequestAsync(request, HttpCompletionOption.ResponseContentRead)
                    .AsTask(timeout.Token))
                {
                    var body = response.Content == null ? null : await response.Content.ReadAsBufferAsync();
                    reply.SetNamedValue("status", JsonValue.CreateNumberValue((int)response.StatusCode));
                    reply.SetNamedValue("headers", Headers(response));
                    reply.SetNamedValue("body", JsonValue.CreateStringValue(
                        body == null || body.Length == 0 ? "" : CryptographicBuffer.EncodeToBase64String(body)));
                }
            }
            catch (Exception e)
            {
                reply.SetNamedValue("error", JsonValue.CreateStringValue(e.Message));
            }
            return reply;
        }

        private static HttpRequestMessage Request(JsonObject message)
        {
            var uri = new Uri(message.GetNamedString("url"));
            if (uri.Scheme != "http" && uri.Scheme != "https")
                throw new ArgumentException("The shell fetches only http and https URLs, not " + uri.Scheme);

            var request = new HttpRequestMessage(new HttpMethod(message.GetNamedString("method")), uri);
            if (message.ContainsKey("body"))
                request.Content = new HttpBufferContent(
                    CryptographicBuffer.DecodeFromBase64String(message.GetNamedString("body")));

            foreach (var item in message.GetNamedArray("headers"))
            {
                var pair = item.GetArray();
                var name = pair.GetStringAt(0);
                var value = pair.GetStringAt(1);
                if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
                if (!ContentHeaders.Contains(name))
                    request.Headers.TryAppendWithoutValidation(name, value);
                else if (request.Content != null)
                    request.Content.Headers.TryAppendWithoutValidation(name, value);
            }
            return request;
        }

        private static JsonArray Headers(HttpResponseMessage response)
        {
            var headers = new JsonArray();
            foreach (var header in response.Headers) headers.Add(Pair(header.Key, header.Value));
            if (response.Content != null)
                foreach (var header in response.Content.Headers) headers.Add(Pair(header.Key, header.Value));
            return headers;
        }

        private static JsonArray Pair(string name, string value)
        {
            var pair = new JsonArray();
            pair.Add(JsonValue.CreateStringValue(name));
            pair.Add(JsonValue.CreateStringValue(value));
            return pair;
        }
    }
}
