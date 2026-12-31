using RabbitEars.Core.Server;

namespace RabbitEars.Core.Session;

/// <summary>Join and TV link codes as the server issues them: `XXXX-XXXX` from 32 symbols without 0, O, 1 or I.</summary>
public static class JoinCode
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>The canonical code for what was typed, ignoring case, spaces and dashes; null for anything else.</summary>
    public static string? Normalize(string text)
    {
        var symbols = new string([.. text.ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c != '-')]);
        return symbols.Length == 8 && symbols.All(Alphabet.Contains) ? $"{symbols[..4]}-{symbols[4..]}" : null;
    }

    /// <summary>The server and code of a join link such as `https://host/join/7KQ4-MNP2`; null for anything else.</summary>
    public static (ServerEndpoint Server, string Code)? ParseLink(string text)
    {
        text = text.Trim();
        if (!text.Contains("://") || !Uri.TryCreate(text, UriKind.Absolute, out var url)) return null;
        var parts = url.AbsolutePath.Trim('/').Split('/');
        if (parts is not ["join", var code] || Normalize(Uri.UnescapeDataString(code)) is not { } normal) return null;
        return ServerEndpoint.FromInput(text) is { } server ? (server, normal) : null;
    }

    /// <summary>What is typed as a code: its letters and digits, uppercased, at most eight, a dash after the fourth.</summary>
    public static string Dashed(string typed)
    {
        var kept = new string([.. typed.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).Take(8)]);
        return kept.Length > 4 ? $"{kept[..4]}-{kept[4..]}" : kept;
    }
}
