using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Tests.Server;

public class ServerKeyTests
{
    private static X509Certificate2 SelfSigned()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Rabbit Ears", key, HashAlgorithmName.SHA256);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx), null);
    }

    [Fact]
    public void PinIsLowercaseHexSha256OfTheSubjectPublicKeyInfo()
    {
        using var cert = SelfSigned();
        var expected = Convert.ToHexStringLower(SHA256.HashData(cert.PublicKey.ExportSubjectPublicKeyInfo()));
        Assert.Equal(expected, ServerKey.Pin(cert));
        Assert.Matches("^[0-9a-f]{64}$", ServerKey.Pin(cert));
    }

    [Fact]
    public void APinnedValidationTakesOnlyThatKeyWhateverTheChainSays()
    {
        using var cert = SelfSigned();
        using var other = SelfSigned();
        var validate = ServerKey.Validation(ServerKey.Pin(cert));
        Assert.True(validate(this, cert, null, SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch));
        Assert.False(validate(this, other, null, SslPolicyErrors.None));
        Assert.False(ServerKey.Validation(null)(this, cert, null, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.True(ServerKey.Validation(null)(this, cert, null, SslPolicyErrors.None));
    }

    [Fact]
    public async Task PresentedReportsTheKeyAHandshakeShows()
    {
        using var cert = SelfSigned();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serving = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var tls = new SslStream(client.GetStream());
            await tls.AuthenticateAsServerAsync(cert);
        });
        var pin = await ServerKey.PresentedAsync("127.0.0.1", port, TestContext.Current.CancellationToken);
        await serving;
        listener.Stop();
        Assert.Equal(ServerKey.Pin(cert), pin);
    }

    [Fact]
    public async Task PresentedThrowsWhereNoHandshakeCompletes()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serving = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await client.GetStream().WriteAsync("HTTP/1.1 400 Bad Request\r\n\r\n"u8.ToArray());
        });
        await Assert.ThrowsAnyAsync<Exception>(() => ServerKey.PresentedAsync("127.0.0.1", port, TestContext.Current.CancellationToken));
        await serving;
        listener.Stop();
    }
}
