using System.Web;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;

namespace RabbitEars.Core.Session;

/// <summary>
/// A <c>rabbit-ears://item/&lt;itemId&gt;</c> or <c>rabbit-ears://play/&lt;itemId&gt;</c> link, each with an optional
/// <c>?profile=&lt;profileId&gt;</c>: the profile it is meant for. The Apple clients' DeepLink.
/// </summary>
public sealed record DeepLink(bool Play, Guid ItemId, Guid? ProfileId)
{
    public const string Scheme = "rabbit-ears";

    /// <summary>Null for anything else, a link with a malformed or repeated profile among them.</summary>
    public static DeepLink? Parse(string? text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || !uri.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase)
            || !text.Contains("://", StringComparison.Ordinal) || uri.UserInfo.Length > 0 || !uri.IsDefaultPort)
            return null;
        bool play;
        if (uri.Host.Equals("play", StringComparison.OrdinalIgnoreCase)) play = true;
        else if (uri.Host.Equals("item", StringComparison.OrdinalIgnoreCase)) play = false;
        else return null;
        var path = uri.AbsolutePath.TrimStart('/');
        if (path.EndsWith('/')) path = path[..^1];
        if (Id(path) is not { } item) return null;
        var profiles = HttpUtility.ParseQueryString(uri.Query).GetValues("profile") ?? [];
        if (profiles.Length > 1) return null;
        Guid? profile = null;
        if (profiles.Length == 1)
        {
            if (Id(profiles[0]) is not { } named) return null;
            profile = named;
        }
        return new DeepLink(play, item, profile);
    }

    /// <summary>The profile to browse as without Who's watching: the one named, when it is here and has no PIN.</summary>
    public Account? Profile(IEnumerable<Account> profiles) =>
        ProfileId is { } id ? profiles.FirstOrDefault(p => p.Id == id && p.HasPin != true) : null;

    /// <summary>
    /// Where the link goes for the profile browsing: null when the server shows it no such item. The item decides, so
    /// Play on a show or season opens its details.
    /// </summary>
    public async Task<Route?> RouteAsync(SignedIn signedIn, CancellationToken cancel)
    {
        if (await signedIn.Api.Items[ItemId].GetAsync(cancellationToken: cancel).OrNoneAsync() is not { } item || item.Id != ItemId) return null;
        return Play && item.Kind is ItemKind.Movie or ItemKind.Episode ? new PlayerRoute(new PlayRequest(ItemId)) : new ItemRoute(ItemId);
    }

    // Only the spec's ids: UUIDv7 with the RFC variant.
    private static Guid? Id(string? text) =>
        Guid.TryParseExact(text, "D", out var id) && id.Version == 7 && id.Variant >> 2 == 0b10 ? id : null;
}
