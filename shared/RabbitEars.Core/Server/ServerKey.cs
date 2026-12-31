using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RabbitEars.Core.Server;

/// <summary>The server's own TLS key, as Me.serverKey pins it: lowercase hex SHA-256 of the SubjectPublicKeyInfo DER.</summary>
public static class ServerKey
{
    public static string Pin(X509Certificate certificate)
    {
        using var cert = new X509Certificate2(certificate);
        return Convert.ToHexStringLower(SHA256.HashData(cert.PublicKey.ExportSubjectPublicKeyInfo()));
    }

    /// <summary>
    /// The validation a connection to endpoint uses: the system's trust without a pin, else exactly
    /// the pinned key, whatever names or authority the certificate claims.
    /// </summary>
    public static RemoteCertificateValidationCallback Validation(string? pin) =>
        (_, certificate, _, errors) => pin is null
            ? errors == SslPolicyErrors.None
            : certificate is not null && Pin(certificate) == pin;

    /// <summary>
    /// The pin of the key a TLS handshake at host and port presents, accepting whatever it is shown;
    /// throws when no handshake completes, as at a server older than its own keys or one that
    /// speaks only plain http there.
    /// </summary>
    public static async Task<string> PresentedAsync(string host, int port, CancellationToken cancel)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, port, cancel).ConfigureAwait(false);
        string? pin = null;
        await using var tls = new SslStream(tcp.GetStream(), false, (_, certificate, _, _) =>
        {
            pin = certificate is null ? null : Pin(certificate);
            return pin is not null;
        });
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cancel).ConfigureAwait(false);
        return pin ?? throw new AuthenticationException("The server presented no certificate.");
    }
}
