using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Session;

/// <summary>A server found on the local network: the name it gives and the address to check, as `192.168.1.5:8477`.</summary>
public sealed record FoundServer(string Name, string Address);

/// <summary>Finds servers on the local network for as long as the browse runs.</summary>
public interface IServerDiscovery
{
    /// <summary>Each server as it answers, possibly more than once; ends when cancel is, or when the network cannot be browsed.</summary>
    IAsyncEnumerable<FoundServer> BrowseAsync(CancellationToken cancel);
}

/// <summary>
/// The server's UDP discovery: a broadcast of <see cref="Request"/> to the server's port, which
/// every server on the same network answers with its port and name. Sends nothing else and no
/// credential.
/// </summary>
public sealed class UdpDiscovery : IServerDiscovery
{
    internal const string Request = "RABBIT-EARS DISCOVER 1";

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    public async IAsyncEnumerable<FoundServer> BrowseAsync([EnumeratorCancellation] CancellationToken cancel)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        var request = Encoding.ASCII.GetBytes(Request);
        while (!cancel.IsCancellationRequested)
        {
            if (!await SendAsync(udp, request, cancel)) yield break;
            using var round = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            round.CancelAfter(Interval);
            while (await ReceiveAsync(udp, round.Token) is { } reply)
                if (Parse(Encoding.UTF8.GetString(reply.Buffer), reply.RemoteEndPoint.Address) is { } found) yield return found;
            if (!round.IsCancellationRequested) yield break;
        }
    }

    /// <summary>A reply from host: `RABBIT-EARS SERVER 1 &lt;port&gt; [name]`; null for anything else.</summary>
    internal static FoundServer? Parse(string reply, IPAddress host)
    {
        var parts = reply.Split(' ', 5);
        if (parts.Length < 4 || parts[0] != "RABBIT-EARS" || parts[1] != "SERVER" || parts[2] != "1") return null;
        if (!int.TryParse(parts[3], out var port) || port is < 1 or > 65535) return null;
        // The port always, so the check asks the server's own port first rather than 443.
        return new FoundServer(parts.Length == 5 && parts[4].Trim().Length > 0 ? parts[4].Trim() : SessionText.ProductName, $"{host}:{port}");
    }

    private static async Task<bool> SendAsync(UdpClient udp, byte[] request, CancellationToken cancel)
    {
        try
        {
            await udp.SendAsync(request, new IPEndPoint(IPAddress.Broadcast, ServerEndpoint.DefaultPort), cancel).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The next reply, or null once the round is over or the socket fails.</summary>
    private static async Task<UdpReceiveResult?> ReceiveAsync(UdpClient udp, CancellationToken round)
    {
        try
        {
            return await udp.ReceiveAsync(round).ConfigureAwait(false);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            return null;
        }
    }
}
