using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Together;

/// <summary>A member as a lobby or a list shows them: "You" for this device, with their picture, else Initial on Color.</summary>
public sealed record MemberRow(string Key, string Name, string Initial, string Color, string? AvatarUrl);

/// <summary>What every Watch Together screen says, in the Apple clients' words.</summary>
public static class TogetherText
{
    public const string WatchTogether = "Watch Together";

    public const string PlayTogether = "Play Together";

    public const string Leave = "Leave";

    public const string LobbyHint = "The lobby will stay open until someone presses play.";

    public const string WaitingTitle = "Waiting for everyone";

    public const string WaitingLine = "Playback starts when everyone is ready.";

    public const string LeavingTitle = "Leaving the player";

    public const string KeepWatching = "Keep Watching";

    public const string LeaveWatchTogether = "Leave Watch Together";

    public const string EndForAll = "End for All";

    /// <summary>The member is on this device; the profile's other devices are not.</summary>
    public static bool IsThisDevice(WatchTogetherMember m, Guid me) => m.AccountId == me && m.ThisDevice != false;

    public static bool IsMember(WatchTogether wt, Guid me) => wt.Members?.Any(m => IsThisDevice(m, me)) == true;

    /// <summary>A member as others are named: the profile's own other device by that device's name.</summary>
    public static string Name(WatchTogetherMember m, Guid me) => (m.AccountId == me ? m.DeviceName : m.Name) ?? "";

    /// <summary>Who is in it, earliest first, each person once whichever devices they are on; the profile's own other devices stay apart.</summary>
    public static List<WatchTogetherMember> People(WatchTogether wt, Guid me)
    {
        var seen = new HashSet<string>();
        return [.. (wt.Members ?? []).Where(m => seen.Add(m.AccountId == me && !IsThisDevice(m, me) ? "device:" + m.DeviceName : m.AccountId.ToString()!))];
    }

    /// <summary>The other people's names, earliest first.</summary>
    public static List<string> Others(WatchTogether wt, Guid me) =>
        [.. People(wt, me).Where(m => !IsThisDevice(m, me)).Select(m => Name(m, me))];

    /// <summary>"Helga", "Helga and Jason", "Helga, Jason and Wren".</summary>
    public static string Names(IReadOnlyList<string> names) =>
        names.Count > 1 ? $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}" : names.FirstOrDefault() ?? "";

    /// <summary>"In sync with Helga and Jason", or "Watch Together" alone in it.</summary>
    public static string SyncLabel(WatchTogether wt, Guid me) => Others(wt, me) is { Count: > 0 } others ? $"In sync with {Names(others)}" : WatchTogether;

    /// <summary>"Watch Together · 3 here", over the lobby.</summary>
    public static string LobbyHeading(WatchTogether wt, Guid me) => $"{WatchTogether} · {People(wt, me).Count} here";

    /// <summary>"Join Helga", naming the earliest member.</summary>
    public static string JoinLabel(WatchTogether wt, Guid me) => wt.Members?.FirstOrDefault() is { } first ? $"Join {Name(first, me)}" : "Join";

    /// <summary>"Helga and Jason are in a Watch Together for Dune.", each person once.</summary>
    public static string Banner(WatchTogether wt, Guid me)
    {
        var names = People(wt, me).Select(m => m.Name ?? "").ToList();
        return $"{Names(names)} {(names.Count == 1 ? "is" : "are")} in a {WatchTogether} for {wt.Title}.";
    }

    /// <summary>"Helga and Jason are still watching Dune."; null alone in it.</summary>
    public static string? StillWatching(WatchTogether wt, Guid me) => Others(wt, me) is { Count: > 0 } others
        ? $"{Names(others)} {(others.Count == 1 ? "is" : "are")} still watching {wt.Title}."
        : null;

    /// <summary>"Helga paused", while another member's pause holds.</summary>
    public static string? Paused(WatchTogether wt, Guid me) =>
        wt.Playing != true && wt.Hold is null && wt.PausedById != me && wt.PausedByName is { Length: > 0 } name ? $"{name} paused" : null;

    /// <summary>"Helga ended Watch Together", when another profile ended it for all.</summary>
    public static string? Ended(WatchTogether wt, Guid me) =>
        wt.EndedById != me && wt.EndedByName is { Length: > 0 } name ? $"{name} ended {WatchTogether}" : null;

    /// <summary>"Alex · iPad" in the waiting list: the device only when the server names it.</summary>
    public static string WaitName(WatchTogetherHoldDevice d) => Words.Join(d.Name, d.DeviceName);

    /// <summary>"(buffering)", after a device's name in the waiting list; "" for a status this client does not know.</summary>
    public static string WaitDetails(WatchTogetherHoldStatus? status) => status switch
    {
        WatchTogetherHoldStatus.Opening => "(opening the player)",
        WatchTogetherHoldStatus.Starting => "(starting the stream)",
        WatchTogetherHoldStatus.Buffering => "(buffering)",
        WatchTogetherHoldStatus.Ready => "(ready)",
        WatchTogetherHoldStatus.Not_responding => "(not responding)",
        _ => "",
    };

    /// <summary>Each person, earliest first, this device's as "You".</summary>
    public static List<MemberRow> Members(WatchTogether wt, Guid me) => [.. People(wt, me).Select((m, i) =>
    {
        var name = IsThisDevice(m, me) ? "You" : Name(m, me);
        return new MemberRow($"{i}:{m.AccountId}:{m.DeviceName}", name, SessionText.Initial(name),
            SessionText.Color(new Account { Id = m.AccountId, Color = m.Color }), m.AvatarUrl);
    })];
}
