using System.Globalization;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Session;

/// <summary>What the session's screens say of people, households and this device.</summary>
internal static class Words
{
    /// <summary>What the pages call the place the person is in until a server has named itself.</summary>
    public const string ProductName = "Rabbit Ears";

    /// <summary>The server's eight profile colors; a profile without one of its own wears the one its id picks.</summary>
    public static readonly string[] Palette = ["#3C4170", "#2E6B5B", "#6B3A2E", "#5B4A8A", "#8A5A2B", "#2E5B8A", "#6B2E5A", "#4A6B2E"];

    // shortcut: the same rule as Format's possessive, written alongside this; use that one once both are merged.
    public static string Possessive(string name)
    {
        if (name.Length == 0 || name.EndsWith('’') || name.EndsWith('\'')) return name;
        var elements = StringInfo.GetTextElementEnumerator(name);
        var last = "";
        while (elements.MoveNext()) last = elements.GetTextElement();
        return last is "s" or "S" ? name + "’" : name + "’s";
    }

    /// <summary>How a sentence names a household: its own name, else its owner's, else "your household".</summary>
    public static string Household(string? name, string? owner) =>
        name ?? (string.IsNullOrEmpty(owner) ? "your household" : $"{Possessive(owner)} household");

    /// <summary>A name's first character as a person reads it, so an emoji is never cut.</summary>
    public static string Initial(string name) => name.Length == 0 ? "" : StringInfo.GetNextTextElement(name).ToUpperInvariant();

    /// <summary>The profile's color, else the palette's by its id's last byte, as the server's ShownColor picks.</summary>
    public static string Color(Account profile) =>
        profile.Color ?? Palette[(profile.Id?.ToByteArray(bigEndian: true)[15] ?? 0) % Palette.Length];

    /// <summary>This device as a sentence names it: "this Xbox", "this PC".</summary>
    public static string Device(ClientInfo client) => client.Name == ClientName.Xbox ? "Xbox" : "PC";

    /// <summary>A 429 as a person reads it, with the wait it names.</summary>
    public static string TooMany(ApiFailure failure)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling((failure.RetryAfter?.TotalSeconds ?? 60) / 60));
        return $"Too many attempts. Try again in {minutes} minute{(minutes == 1 ? "" : "s")}.";
    }

    /// <summary>`9:41`: minutes and seconds left, the second begun counting as whole.</summary>
    public static string Clock(TimeSpan left)
    {
        var seconds = (int)Math.Ceiling(left.TotalSeconds);
        return $"{seconds / 60}:{seconds % 60:00}";
    }
}
