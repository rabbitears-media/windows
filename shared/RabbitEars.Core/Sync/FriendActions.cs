using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

/// <summary>
/// The adult's friend and profile-offer writes that replay, each made in the replica at once.
/// Accepting does not replay, so it is never queued.
/// </summary>
public static class FriendActions
{
    /// <summary>Sends a request under a client-chosen id, which the replica holds until the server's own row comes.</summary>
    public static Task SendFriendRequestAsync(this ActionQueue queue, Guid id, string email, Guid profileId) =>
        queue.ActAsync(profileId, "sendFriendRequest",
            _ => queue.Api.FriendRequests.ToPostRequestInformation(new FriendRequestInput { Id = id, Email = email }),
            [ActionQueue.Touch("friend_request", id)],
            (db, at) => db.Execute("INSERT INTO friend_request(id, from_id, email, created_at, expires_at) VALUES (?1, ?2, ?3, ?4, ?5)",
                id, profileId, email, at.ToUnixTimeMilliseconds(), (at + FriendRows.Life).ToUnixTimeMilliseconds()));

    /// <summary>The sender's own request goes.</summary>
    public static Task WithdrawFriendRequestAsync(this ActionQueue queue, Guid id, Guid profileId) =>
        queue.ActAsync(profileId, "deleteFriendRequest",
            _ => queue.Api.FriendRequests[id].ToDeleteRequestInformation(),
            [ActionQueue.Touch("friend_request", id)],
            (db, _) => db.Execute("DELETE FROM friend_request WHERE id = ?1", id));

    /// <summary>A request to the adult is declined, which only they ever see: their list hides it by the decline row.</summary>
    public static Task DeclineFriendRequestAsync(this ActionQueue queue, Guid id, Guid profileId) =>
        queue.ActAsync(profileId, "deleteFriendRequest",
            _ => queue.Api.FriendRequests[id].ToDeleteRequestInformation(),
            [ActionQueue.Touch("friend_request_decline", profileId, id)],
            (db, at) => db.Execute("INSERT OR IGNORE INTO friend_request_decline(account_id, request_id, created_at) VALUES (?1, ?2, ?3)",
                profileId, id, at.ToUnixTimeMilliseconds()));

    /// <summary>An offer of a profile of the household, which stands among the household's as the server will have it.</summary>
    public static Task SendProfileOfferAsync(this ActionQueue queue, Guid id, Guid profile, string email, Guid profileId) =>
        queue.ActAsync(profileId, "sendProfileOffer",
            _ => queue.Api.Household.Offers.ToPostRequestInformation(new ProfileOfferInput { Id = id, ProfileId = profile, Email = email }),
            [ActionQueue.Touch("profile_offer", id)],
            (db, at) => db.Execute("""
                INSERT INTO profile_offer(id, profile_id, household_id, from_id, email, created_at, expires_at, modified_at)
                SELECT ?1, ?2, household_id, ?3, ?4, ?5, ?6, ?5 FROM replica_meta
                """, id, profile, profileId, email, at.ToUnixTimeMilliseconds(), (at + FriendRows.Life).ToUnixTimeMilliseconds()));

    public static Task WithdrawProfileOfferAsync(this ActionQueue queue, Guid id, Guid profileId) =>
        queue.ActAsync(profileId, "deleteProfileOffer",
            _ => queue.Api.Household.Offers[id].ToDeleteRequestInformation(),
            [ActionQueue.Touch("profile_offer", id)],
            (db, _) => db.Execute("DELETE FROM profile_offer WHERE id = ?1", id));

    /// <summary>An offer to the adult is declined, which only they ever see.</summary>
    public static Task DeclineProfileOfferAsync(this ActionQueue queue, Guid id, Guid profileId) =>
        queue.ActAsync(profileId, "deleteProfileOffer",
            _ => queue.Api.Household.Offers[id].ToDeleteRequestInformation(),
            [ActionQueue.Touch("profile_offer_decline", profileId, id)],
            (db, at) => db.Execute("INSERT OR IGNORE INTO profile_offer_decline(account_id, offer_id, created_at) VALUES (?1, ?2, ?3)",
                profileId, id, at.ToUnixTimeMilliseconds()));

    /// <summary>A friendship is stored once, its ids in byte order, which the text of an id keeps.</summary>
    public static Task DeleteFriendAsync(this ActionQueue queue, Guid friend, Guid profileId)
    {
        var (low, high) = string.CompareOrdinal(profileId.ToString(), friend.ToString()) < 0 ? (profileId, friend) : (friend, profileId);
        return queue.ActAsync(profileId, "deleteFriend",
            _ => queue.Api.Friends[friend].ToDeleteRequestInformation(),
            [ActionQueue.Touch("friendship", low, high)],
            (db, _) => db.Execute("DELETE FROM friendship WHERE (a_id = ?1 AND b_id = ?2) OR (a_id = ?2 AND b_id = ?1)", low, high));
    }
}
