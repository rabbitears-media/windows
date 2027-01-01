using System.Globalization;
using System.Text.RegularExpressions;

namespace RabbitEars.Core.Settings;

/// <summary>What Friends and Household's offers say. None of it tells whether an email belongs to anyone.</summary>
public static partial class FriendsText
{
    /// <summary>Every send the server took says this, whoever holds the email.</summary>
    public const string Sent = "If they’re on this server, they’ll get your friend request.";
    public const string InvalidEmail = "Enter a valid email address.";
    public const string TooMany = "You’ve sent a lot of requests today. Try again later.";
    public const string NoLongerAdded = "This person can no longer be added.";
    public const string Wants = "Wants to be friends";
    public const string None = "No friends yet. Add someone by their email to share playlists and watch together.";
    public const string Help = "Friends can share playlists and watch together with you. They don’t join your household.";
    public const string RemoveMessage = "They won’t be told. Playlists you’ve shared stay shared until you stop sharing them.";
    public const string OfferSent = "If they’re on this server, they’ll get your offer.";
    public const string TooManyOffers = "You’ve sent a lot of offers today. Try again later.";

    /// <summary>Where the server holds an adult's picture, which it answers not found for a kid and for an adult without one.</summary>
    internal static string? Avatar(Sync.PersonCard person) => person.Adult ? $"/api/v2/profiles/{person.Id}/avatar" : null;

    public static string RemoveTitle(string name) => $"Remove {name}?";

    public static string OfferHelp(string name) =>
        $"Offer {name} to an adult in another household by their email. Once they accept, {name} appears in Who’s watching there "
        + $"with the same watch history, playlists and limits, and the adults there can change {Format.Words.Possessive(name)} settings as you can.";

    public static string ProfileNoLongerAdded(string name) => $"{name} can no longer be added.";

    /// <summary>The email's syntax alone, once trimmed.</summary>
    public static bool IsEmail(string text) => Email().IsMatch(text.Trim());

    /// <summary>"Sent Mar 1, 2026 · Expires Mar 31, 2026", each day as it falls here.</summary>
    internal static string Dates(DateTimeOffset? created, DateTimeOffset? expires, TimeProvider time) =>
        $"Sent {Day(created, time)} · Expires {Day(expires, time)}";

    /// <summary>"Friends today", "Friends 12d", "Friends 2y".</summary>
    internal static string Friendship(DateTimeOffset since, DateTimeOffset now)
    {
        var days = Math.Max(0, (int)Math.Floor((now - since).TotalDays));
        return days switch
        {
            0 => "Friends today",
            < 365 => $"Friends {days}d",
            _ => $"Friends {days / 365}y",
        };
    }

    private static string Day(DateTimeOffset? at, TimeProvider time) =>
        at is { } instant ? TimeZoneInfo.ConvertTime(instant, time.LocalTimeZone).ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : "";

    [GeneratedRegex(@"^[^@\s]+@[^@\s.]+(\.[^@\s.]+)+$")]
    private static partial Regex Email();
}
