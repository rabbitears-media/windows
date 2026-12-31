using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbitEars.Core.Tests;

/// <summary>
/// The server's recorded answers: `0.60.0`, the oldest server the app supports, and `current` and
/// `future` from the contract-fixtures archive the built-for release attaches. Never edited by
/// hand.
/// </summary>
public static partial class Contract
{
    public static readonly string[] Sets = ["0.60.0", "current", "future"];

    public static string Read(string set, string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Contract", set, file));

    public static string Resource(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Resources", file));

    /// <summary>
    /// A server answering each recorded operation with the set's answer: the recorded path itself,
    /// else the same path with other ids, a success before a refusal.
    /// </summary>
    public static FakeServer Server(string set)
    {
        var server = new FakeServer();
        using var manifest = JsonDocument.Parse(Read(set, "manifest.json"));
        var files = manifest.RootElement.GetProperty("files").EnumerateArray()
            .Select(f => (File: f.GetProperty("file").GetString()!, Method: f.GetProperty("method").GetString()!,
                Path: f.GetProperty("path").GetString()!, Status: f.GetProperty("status").GetInt32()))
            .Where(f => f.File.EndsWith(".json", StringComparison.Ordinal))
            // Routes added later win: successes after refusals, and the recorded path itself last.
            .OrderByDescending(f => f.Status).ToList();
        static string Under(string path) => path.StartsWith("/api/v2", StringComparison.Ordinal) ? path[7..] : path;
        foreach (var f in files)
            server.Json(f.Method, Id().Replace(Under(new Uri("https://x" + f.Path).AbsolutePath), "{id}"), Read(set, f.File), f.Status);
        foreach (var f in files)
            server.Json(f.Method, Under(new Uri("https://x" + f.Path).AbsolutePath), Read(set, f.File), f.Status);
        return server;
    }

    [GeneratedRegex("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")]
    private static partial Regex Id();
}
