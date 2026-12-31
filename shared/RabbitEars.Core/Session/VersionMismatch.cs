namespace RabbitEars.Core.Session;

/// <summary>A server that answered, but with what this build can't use, named by the version its Health gives.</summary>
public sealed record VersionMismatch(string Title, string Detail)
{
    /// <summary>The server refused this build as older than the oldest it still supports.</summary>
    internal static VersionMismatch ClientBehind(string host) =>
        new("This app needs an update", $"{host} no longer supports this version. Update Rabbit Ears to continue.");

    internal static VersionMismatch ServerBehind(string host, string server) =>
        new("This server needs an update", $"{host} runs Rabbit Ears {server}. This app needs {ClientInfo.FloorVersion} or later.");

    /// <summary>Not too old, yet its answers don't read; a null server is a Health that answered but did not read either.</summary>
    internal static VersionMismatch Differs(string host, string? server) =>
        new("This app and the server don’t match", server is null
            ? $"{host} runs a Rabbit Ears this app can’t read; this app was built for {ClientInfo.ApiVersion}. Update whichever is older."
            : $"{host} runs Rabbit Ears {server}; this app was built for {ClientInfo.ApiVersion}. Update whichever is older.");

    /// <summary>What a server whose answers don't read is, by the version its Health names, if any.</summary>
    internal static VersionMismatch For(string host, string? server) =>
        string.IsNullOrEmpty(server) ? Differs(host, null)
        : Precedes(server, ClientInfo.FloorVersion) ? ServerBehind(host, server)
        : Differs(host, server);

    /// <summary>Whether version is older than floor, by their numbers.</summary>
    internal static bool Precedes(string version, string floor)
    {
        var a = Numbers(version);
        var b = Numbers(floor);
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            if (a[i] != b[i]) return a[i] < b[i];
        return a.Length < b.Length;
    }

    private static int[] Numbers(string version) =>
        [.. version.Split('.').Select(p => int.TryParse(new string([.. p.TakeWhile(char.IsAsciiDigit)]), out var n) ? n : 0)];

    /// <summary>As one line, where a failure is said in its place.</summary>
    public override string ToString() => $"{Title}. {Detail}";
}
