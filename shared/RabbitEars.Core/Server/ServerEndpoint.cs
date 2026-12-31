using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace RabbitEars.Core.Server;

/// <summary>
/// Where a server answers: its origin, and the pin of its own TLS key when it is reached over TLS
/// with a key no certificate authority vouches for. The server's one port takes TLS and plain
/// http alike.
/// </summary>
public sealed partial record ServerEndpoint(Uri BaseUri, string? Pin = null)
{
    /// <summary>The port a server takes plain http on unless told otherwise.</summary>
    public const int DefaultPort = 8477;

    /// <summary>Over https, whether trusted by the system or by the server's pinned key.</summary>
    public bool Encrypted => BaseUri.Scheme == Uri.UriSchemeHttps;

    public Uri ApiBase => new(BaseUri, "/api/v2");

    /// <summary>
    /// Where the player loads media from. A pinned server's media goes over plain http at the same
    /// port, as on Apple: the system player cannot be told the pin, and each media URL carries its
    /// own short-lived authorization rather than the device token.
    /// </summary>
    public Uri MediaBase => Pin is null ? BaseUri : new UriBuilder(BaseUri) { Scheme = Uri.UriSchemeHttp }.Uri;

    /// <summary>
    /// What a person typed or pasted, tidied to an https origin: a scheme, path, query or user typed
    /// with it is dropped, and so is port 443. Null for what is no server address.
    /// </summary>
    public static ServerEndpoint? FromInput(string input)
    {
        var text = input.Trim();
        if (text.Length == 0 || text.Any(char.IsWhiteSpace)) return null;
        if (!Uri.TryCreate(text.Contains("://") ? text : "https://" + text, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        if (uri.Host.Length == 0 || uri.Host.StartsWith('.') || uri.Host.EndsWith('.')) return null;
        // A port typed as its scheme's own, as http://nas:80, is still the one to ask at.
        var typed = !uri.IsDefaultPort || TypedPort().IsMatch(text);
        var port = typed && uri.Port != 443 ? uri.Port : -1;
        return new ServerEndpoint(new UriBuilder(Uri.UriSchemeHttps, uri.Host.ToLowerInvariant(), port).Uri);
    }

    /// <summary>The plain http origin a check falls back to: this one's port when it names one, else the server's own.</summary>
    public ServerEndpoint Plain => new(new UriBuilder(Uri.UriSchemeHttp, BaseUri.Host, BaseUri.IsDefaultPort ? DefaultPort : BaseUri.Port).Uri);

    /// <summary>The same host and port over TLS, trusting only the key whose pin is given.</summary>
    public ServerEndpoint Pinned(string pin) => new(new UriBuilder(Uri.UriSchemeHttps, BaseUri.Host, BaseUri.Port).Uri, pin);

    /// <summary>
    /// The address as a person reads it, and the Server field reads back: the host, with the port
    /// only when it is not the default, 443 over https and the server's own over plain http.
    /// </summary>
    public string Display
    {
        get
        {
            var host = BaseUri.HostNameType == UriHostNameType.IPv6 ? BaseUri.Host : BaseUri.IdnHost;
            var standard = Encrypted && Pin is null ? 443 : DefaultPort;
            return BaseUri.Port == standard ? host : $"{host}:{BaseUri.Port}";
        }
    }

    /// <summary>
    /// Whether the host is on a local network: a private, link-local or loopback address, localhost
    /// or a .local name. Plain http is offered only for such a host.
    /// </summary>
    public bool IsLocalNetwork
    {
        get
        {
            var host = BaseUri.IdnHost.Trim('[', ']').ToLowerInvariant();
            if (host == "localhost" || host.EndsWith(".local", StringComparison.Ordinal)) return true;
            if (!IPAddress.TryParse(host, out var ip)) return false;
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
                return ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal || (ip.IsIPv4MappedToIPv6 && new ServerEndpoint(new Uri($"http://{ip.MapToIPv4()}")).IsLocalNetwork);
            var b = ip.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }
    }

    [GeneratedRegex(@"^(?:[a-z]+://)?(?:[^@/]*@)?(?:\[[^\]]*\]|[^:/?#\[]*):\d+", RegexOptions.IgnoreCase)]
    private static partial Regex TypedPort();
}
