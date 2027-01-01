using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

/// <summary>Who a movie, show or channel is for, applied to the replica and queued for replay.</summary>
public static class AudienceActions
{
    /// <summary>
    /// setAudience, or clearAudience for null: a movie or show cleared then goes by its rating and a
    /// channel is for adults. Its seasons, episodes and videos follow it through the replica's views.
    /// </summary>
    public static Task SetAudienceAsync(this ActionQueue queue, Audience? audience, Guid item, Guid profileId) =>
        queue.ActAsync(profileId, audience is null ? "clearAudience" : "setAudience",
            _ => audience is { } value
                ? queue.Api.Items[item].Audience.ToPutRequestInformation(new AudienceInput { Audience = value })
                : queue.Api.Items[item].Audience.ToDeleteRequestInformation(),
            [ActionQueue.Touch("item", item)],
            // shown_audience is what the server's projection will say; until then a cleared mark falls back to the rating.
            (db, _) => db.Execute("""
                UPDATE item SET audience = ?1, shown_audience = COALESCE(?1,
                    CASE kind WHEN 'channel' THEN 'adults' ELSE (
                        SELECT CASE WHEN s.content_rating IN ('G', 'TV-Y', 'TV-Y7', 'TV-G') THEN 'kids'
                            WHEN s.content_rating IN ('PG', 'PG-13', 'TV-PG', 'TV-14') THEN 'everyone'
                            ELSE 'adults' END FROM shown_metadata s WHERE s.item_id = item.id) END)
                WHERE id = ?2
                """, audience?.ToString().ToLowerInvariant(), item));
}
