using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Requests;

/// <summary>A TMDB title as a tile: its poster, caption and status badge, opening the library's page when the profile can open it, else its page in Requests.</summary>
internal static class RequestCards
{
    /// <summary>The library items among titles' itemIds the profile may open; a replica not yet made holds none.</summary>
    internal static async Task<HashSet<Guid>> OpenableAsync(Sync.SyncSession sync, Guid profile, IEnumerable<Guid?> itemIds)
    {
        var ids = itemIds.OfType<Guid>().Distinct().ToList();
        if (ids.Count == 0) return [];
        try
        {
            return await sync.Replica.ReadAsync(db => RequestRows.Openable(db, profile, ids));
        }
        catch (ReplicaException)
        {
            return [];
        }
    }

    /// <summary>The route a title opens: the library's page when itemId is one the replica holds, else its page in Requests.</summary>
    internal static Route RouteOf(TitleKind kind, long tmdbId, Guid? itemId, HashSet<Guid> openable) =>
        itemId is { } id && openable.Contains(id) ? new ItemRoute(id) : new RequestTitleRoute(kind, tmdbId);

    /// <summary>The tile of a title; null for one without a kind, id or name, which this build cannot open.</summary>
    internal static Card? Of(DiscoverTitle title, HashSet<Guid> openable)
    {
        if (title is not { Kind: { } kind, TmdbId: { } tmdbId, Title: { } name }) return null;
        var state = RequestsText.StateOf(title.ItemId, title.Request?.Status);
        return new Card($"{kind}-{tmdbId}", name, RequestsText.Caption(kind, title.ReleaseDate), title.PosterUrl, CardShape.Poster, WatchSteps.Unwatched,
            RouteOf(kind, tmdbId, title.ItemId, openable))
        {
            Badge = RequestsText.StatusLabel(state) is { } label ? new CardBadge(label, RequestsText.StatusColor(state)) : null,
        };
    }
}
