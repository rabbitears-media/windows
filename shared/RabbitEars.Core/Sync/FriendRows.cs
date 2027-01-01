using Microsoft.Data.Sqlite;

namespace RabbitEars.Core.Sync;

/// <summary>A person on a card: Color null wears the palette's for the id; Adult, for whom the server may hold a picture.</summary>
internal sealed record PersonCard(Guid Id, string Name, string? Color, bool Adult);

internal sealed record ReceivedRequest(Guid Id, PersonCard From);

internal sealed record SentRequest(Guid Id, string Email, DateTimeOffset? CreatedAt, DateTimeOffset? ExpiresAt);

internal sealed record FriendEntry(PersonCard Person, string? Email, DateTimeOffset? Since);

internal sealed record ReceivedOffer(Guid Id, PersonCard Profile, string FromName);

internal sealed record SentOffer(Guid Id, string Email, string ProfileName, DateTimeOffset? CreatedAt, DateTimeOffset? ExpiresAt);

/// <summary>
/// The replica's reads for Friends and the household's offers, as listFriendRequests, listFriends
/// and listProfileOffers answer them, for the adult at ?1 and the instant ?2 in milliseconds (an
/// instant alone at ?1 where no adult is named). The
/// people views leave out whom the adult does not see.
/// </summary>
internal static class FriendRows
{
    /// <summary>A request lives 30 days from when it is sent.</summary>
    internal static readonly TimeSpan Life = TimeSpan.FromDays(30);

    /// <summary>
    /// Requests to the adult that are live, not declined, not from a friend already, and from someone
    /// whose card stands, which accepting would refuse otherwise.
    /// </summary>
    internal static List<ReceivedRequest> Received(SqliteConnection db, Guid me, DateTimeOffset now) => db.Rows("""
        SELECT r.id, r.from_id, c.name, c.color, c.kind FROM friend_request_in r
        JOIN account_card c ON c.id = r.from_id AND c.revoked_at IS NULL
        WHERE r.to_id = ?1 AND r.expires_at > ?2
            AND NOT EXISTS (SELECT 1 FROM friend_request_decline d WHERE d.account_id = ?1 AND d.request_id = r.id)
            AND NOT EXISTS (SELECT 1 FROM friendship f WHERE (f.a_id = ?1 AND f.b_id = r.from_id) OR (f.b_id = ?1 AND f.a_id = r.from_id))
        ORDER BY r.created_at DESC, r.id DESC
        """,
        r => new ReceivedRequest(ReplicaRows.Id(r, "id")!.Value, Card(r, "from_id")), me, now.ToUnixTimeMilliseconds());

    internal static List<SentRequest> Sent(SqliteConnection db, Guid me, DateTimeOffset now) => db.Rows("""
        SELECT id, email, created_at, expires_at FROM friend_request WHERE from_id = ?1 AND expires_at > ?2
        ORDER BY created_at DESC, id DESC
        """,
        r => new SentRequest(ReplicaRows.Id(r, "id")!.Value, r.GetString(1), ReplicaRows.Instant(ReplicaRows.Long(r, "created_at")), ReplicaRows.Instant(ReplicaRows.Long(r, "expires_at"))),
        me, now.ToUnixTimeMilliseconds());

    internal static List<FriendEntry> Friends(SqliteConnection db, Guid me) => db.Rows("""
        SELECT c.id, c.name, c.color, c.kind, e.email, f.created_at FROM friendship f
        JOIN account_card c ON c.id = CASE WHEN f.a_id = ?1 THEN f.b_id ELSE f.a_id END
        LEFT JOIN friend_card e ON e.id = c.id
        WHERE (f.a_id = ?1 OR f.b_id = ?1) AND c.revoked_at IS NULL AND NOT COALESCE(c.pending, 0)
        ORDER BY c.name COLLATE NOCASE, c.id
        """,
        r => new FriendEntry(Card(r, "id"), ReplicaRows.Text(r, "email"), ReplicaRows.Instant(ReplicaRows.Long(r, "created_at"))), me);

    /// <summary>Offers to the adult that are live and not declined, of a profile whose card stands and is not pending.</summary>
    internal static List<ReceivedOffer> OffersReceived(SqliteConnection db, Guid me, DateTimeOffset now) => db.Rows("""
        SELECT o.id, o.profile_id, p.name, p.color, p.kind, f.name AS from_name FROM profile_offer_in o
        JOIN account_card p ON p.id = o.profile_id AND p.revoked_at IS NULL AND NOT COALESCE(p.pending, 0)
        JOIN account_card f ON f.id = o.from_id
        WHERE o.to_id = ?1 AND o.expires_at > ?2
            AND NOT EXISTS (SELECT 1 FROM profile_offer_decline d WHERE d.account_id = ?1 AND d.offer_id = o.id)
        ORDER BY o.created_at DESC, o.id DESC
        """,
        r => new ReceivedOffer(ReplicaRows.Id(r, "id")!.Value, Card(r, "profile_id"), r.GetString(r.GetOrdinal("from_name"))), me, now.ToUnixTimeMilliseconds());

    /// <summary>The household's live offers, whichever of its adults sent them.</summary>
    internal static List<SentOffer> OffersSent(SqliteConnection db, DateTimeOffset now) => db.Rows("""
        SELECT o.id, o.email, c.name, o.created_at, o.expires_at FROM profile_offer o
        JOIN account_card c ON c.id = o.profile_id
        WHERE o.expires_at > ?1
        ORDER BY o.created_at DESC, o.id DESC
        """,
        r => new SentOffer(ReplicaRows.Id(r, "id")!.Value, r.GetString(1), r.GetString(2), ReplicaRows.Instant(ReplicaRows.Long(r, "created_at")), ReplicaRows.Instant(ReplicaRows.Long(r, "expires_at"))),
        now.ToUnixTimeMilliseconds());

    /// <summary>Whether the adult's own live request to the email stands, compared as written.</summary>
    internal static bool RequestStands(SqliteConnection db, Guid me, string email, DateTimeOffset now) =>
        db.Long("SELECT EXISTS (SELECT 1 FROM friend_request WHERE from_id = ?1 AND email = ?2 AND expires_at > ?3)", me, email, now.ToUnixTimeMilliseconds()) == 1;

    /// <summary>Whether a live offer of the profile to the email stands for the household, whoever sent it.</summary>
    internal static bool OfferStands(SqliteConnection db, Guid profile, string email, DateTimeOffset now) =>
        db.Long("SELECT EXISTS (SELECT 1 FROM profile_offer WHERE profile_id = ?1 AND email = ?2 AND expires_at > ?3)", profile, email, now.ToUnixTimeMilliseconds()) == 1;

    private static PersonCard Card(SqliteDataReader r, string id) =>
        new(ReplicaRows.Id(r, id)!.Value, r.GetString(r.GetOrdinal("name")), ReplicaRows.Text(r, "color"), ReplicaRows.Text(r, "kind") == "adult");
}
