using Microsoft.Data.Sqlite;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>The friends' and offers' reads: what listFriendRequests, listFriends and listProfileOffers answer, from the replica's people views.</summary>
public class FriendRowsTests
{
    internal static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    internal static readonly Guid Ada = Guid.Parse("01a2cbfa-7001-7000-8000-00000000000a");
    internal static readonly Guid Bo = Guid.Parse("01a2cbfa-7001-7000-8000-00000000000b");
    internal static readonly Guid Cy = Guid.Parse("01a2cbfa-7001-7000-8000-00000000000c");
    internal static readonly Guid Dee = Guid.Parse("01a2cbfa-7001-7000-8000-00000000000d");
    internal static readonly Guid Eve = Guid.Parse("01a2cbfa-7001-7000-8000-00000000000e");
    internal static readonly Guid Fay = Guid.Parse("01a2cbfa-7001-7000-8000-00000000000f");

    internal static long Ms(double days) => Now.AddDays(days).ToUnixTimeMilliseconds();

    /// <summary>A person's card, shown to the admin unless unseen.</summary>
    internal static void Person(SqliteConnection db, Guid id, string name, string kind = "adult", string? color = "#112233", bool seen = true, bool revoked = false, bool pending = false, string? email = null)
    {
        db.Execute("INSERT INTO account_card (id, name, kind, color, revoked_at, pending) VALUES (?1, ?2, ?3, ?4, ?5, ?6)", id, name, kind, color, revoked ? 1 : null, pending);
        if (seen) db.Execute("INSERT INTO account_visible (profile_id, account_id) VALUES (?1, ?2)", Admin, id);
        if (email is not null) db.Execute("INSERT INTO friend_card (id, email) VALUES (?1, ?2)", id, email);
    }

    /// <summary>Writes body to the replica and lets its followers hear that the rows it names changed, as a sync would.</summary>
    internal static Task Commit(Replica replica, Action<SqliteConnection> body, params (string Table, object[] Key)[] changed) =>
        replica.WriteAsync(db =>
        {
            body(db);
            var changes = new ReplicaChanges();
            foreach (var (table, key) in changed) changes.Add(table, new RowKey(key));
            return (0, changes);
        });

    internal static void Request(SqliteConnection db, Guid id, Guid from, double created, double expires) =>
        db.Execute("INSERT INTO friend_request_in (id, from_id, to_id, created_at, expires_at) VALUES (?1, ?2, ?3, ?4, ?5)", id, from, Admin, Ms(created), Ms(expires));

    internal static void Offer(SqliteConnection db, Guid id, Guid profile, Guid from, double created, double expires) =>
        db.Execute("INSERT INTO profile_offer_in (id, profile_id, from_id, to_id, created_at, expires_at) VALUES (?1, ?2, ?3, ?4, ?5, ?6)", id, profile, from, Admin, Ms(created), Ms(expires));

    private static Guid Id(int n) => Guid.Parse($"01a2cbfa-7002-7000-8000-{n:D12}");

    private static async Task<Replica> Adult(Scratch scratch)
    {
        var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        await Seed(replica, db =>
        {
            Person(db, Ada, "Ada");
            Person(db, Bo, "bo", email: "bo@example.test");
            Person(db, Cy, "Cy", seen: false);
            Person(db, Dee, "Dee", revoked: true);
            Person(db, Eve, "Eve", pending: true);
            Person(db, Fay, "Fay", color: null, kind: "kid");
        });
        return replica;
    }

    [Fact]
    public async Task RequestsReceivedAreLiveUndeclinedFromSomeoneNotAFriendWhoseCardStandsNewestFirst()
    {
        using var scratch = new Scratch();
        using var replica = await Adult(scratch);
        await Seed(replica, db =>
        {
            Request(db, Id(1), Ada, -5, 25);
            Request(db, Id(2), Ada, -6, -1);
            Request(db, Id(3), Bo, -4, 26);
            Request(db, Id(4), Fay, -3, 27);
            Request(db, Id(5), Cy, -2, 28);
            Request(db, Id(6), Dee, -2, 28);
            Request(db, Id(7), Eve, -1, 29);
            db.Execute("INSERT INTO friend_request_decline (account_id, request_id, created_at) VALUES (?1, ?2, 0)", Admin, Id(7));
            db.Execute("INSERT INTO friendship (a_id, b_id, created_at) VALUES (?1, ?2, ?3)", Admin, Bo, Ms(-10));
        });

        var received = await replica.ReadAsync(db => FriendRows.Received(db, Admin, Now));

        Assert.Equal([Id(4), Id(1)], received.Select(r => r.Id));
        Assert.Equal(new PersonCard(Fay, "Fay", null, false), received[0].From);
        Assert.Equal(new PersonCard(Ada, "Ada", "#112233", true), received[1].From);
    }

    [Fact]
    public async Task RequestsSentAreTheAdultsOwnLiveOnesNewestFirst()
    {
        using var scratch = new Scratch();
        using var replica = await Adult(scratch);
        await Seed(replica, db =>
        {
            db.Execute("INSERT INTO friend_request (id, from_id, email, created_at, expires_at) VALUES (?1, ?2, 'a@example.test', ?3, ?4)", Id(1), Admin, Ms(-5), Ms(25));
            db.Execute("INSERT INTO friend_request (id, from_id, email, created_at, expires_at) VALUES (?1, ?2, 'b@example.test', ?3, ?4)", Id(2), Admin, Ms(-2), Ms(28));
            db.Execute("INSERT INTO friend_request (id, from_id, email, created_at, expires_at) VALUES (?1, ?2, 'old@example.test', ?3, ?4)", Id(3), Admin, Ms(-40), Ms(-10));
            db.Execute("INSERT INTO friend_request (id, from_id, email, created_at, expires_at) VALUES (?1, ?2, 'kit@example.test', ?3, ?4)", Id(4), Kid, Ms(-1), Ms(29));
        });

        var sent = await replica.ReadAsync(db => FriendRows.Sent(db, Admin, Now));

        Assert.Equal([(Id(2), "b@example.test"), (Id(1), "a@example.test")], sent.Select(r => (r.Id, r.Email)));
        Assert.Equal(Now.AddDays(-2), sent[0].CreatedAt);
        Assert.Equal(Now.AddDays(28), sent[0].ExpiresAt);
    }

    [Fact]
    public async Task FriendsAreEitherSideOfAFriendshipByNameWithTheirEmailAndSince()
    {
        using var scratch = new Scratch();
        using var replica = await Adult(scratch);
        await Seed(replica, db =>
        {
            db.Execute("INSERT INTO friendship (a_id, b_id, created_at) VALUES (?1, ?2, ?3)", Admin, Bo, Ms(-12));
            db.Execute("INSERT INTO friendship (a_id, b_id, created_at) VALUES (?1, ?2, ?3)", Ada, Admin, Ms(-400));
            db.Execute("INSERT INTO friendship (a_id, b_id, created_at) VALUES (?1, ?2, ?3)", Admin, Cy, Ms(-1));
            db.Execute("INSERT INTO friendship (a_id, b_id, created_at) VALUES (?1, ?2, ?3)", Admin, Dee, Ms(-1));
            db.Execute("INSERT INTO friendship (a_id, b_id, created_at) VALUES (?1, ?2, ?3)", Admin, Eve, Ms(-1));
            db.Execute("INSERT INTO friendship (a_id, b_id, created_at) VALUES (?1, ?2, ?3)", Ada, Bo, Ms(-1));
        });

        var friends = await replica.ReadAsync(db => FriendRows.Friends(db, Admin));

        Assert.Equal(["Ada", "bo"], friends.Select(f => f.Person.Name));
        Assert.Equal([null, "bo@example.test"], friends.Select(f => f.Email));
        Assert.Equal([Now.AddDays(-400), Now.AddDays(-12)], friends.Select(f => f.Since));
    }

    [Fact]
    public async Task OffersReceivedAreLiveUndeclinedOfAProfileWhoseCardStandsAndIsNotPending()
    {
        using var scratch = new Scratch();
        using var replica = await Adult(scratch);
        await Seed(replica, db =>
        {
            Offer(db, Id(1), Fay, Ada, -5, 25);
            Offer(db, Id(2), Fay, Ada, -6, -1);
            Offer(db, Id(3), Eve, Ada, -4, 26);
            Offer(db, Id(4), Dee, Ada, -4, 26);
            Offer(db, Id(5), Fay, Ada, -3, 27);
            Offer(db, Id(6), Fay, Cy, -2, 28);
            db.Execute("INSERT INTO profile_offer_decline (account_id, offer_id, created_at) VALUES (?1, ?2, 0)", Admin, Id(5));
        });

        var offers = await replica.ReadAsync(db => FriendRows.OffersReceived(db, Admin, Now));

        var offer = Assert.Single(offers);
        Assert.Equal((Id(1), "Fay", "Ada"), (offer.Id, offer.Profile.Name, offer.FromName));
    }

    [Fact]
    public async Task OffersSentAreTheHouseholdsLiveOnesWhoeverSentThem()
    {
        using var scratch = new Scratch();
        using var replica = await Adult(scratch);
        await Seed(replica, db =>
        {
            db.Execute("INSERT INTO profile_offer (id, profile_id, from_id, email, created_at, expires_at) VALUES (?1, ?2, ?3, 'x@example.test', ?4, ?5)", Id(1), Kid, Admin, Ms(-5), Ms(25));
            db.Execute("INSERT INTO profile_offer (id, profile_id, from_id, email, created_at, expires_at) VALUES (?1, ?2, ?3, 'y@example.test', ?4, ?5)", Id(2), Admin, Ada, Ms(-2), Ms(28));
            db.Execute("INSERT INTO profile_offer (id, profile_id, from_id, email, created_at, expires_at) VALUES (?1, ?2, ?3, 'old@example.test', ?4, ?5)", Id(3), Kid, Admin, Ms(-40), Ms(-10));
        });

        var offers = await replica.ReadAsync(db => FriendRows.OffersSent(db, Now));

        Assert.Equal([(Id(2), "y@example.test", "admin@example.test"), (Id(1), "x@example.test", "Kit")], offers.Select(o => (o.Id, o.Email, o.ProfileName)));
    }

    [Fact]
    public async Task AStandingRequestOrOfferIsALiveOneToTheSameEmail()
    {
        using var scratch = new Scratch();
        using var replica = await Adult(scratch);
        await Seed(replica, db =>
        {
            db.Execute("INSERT INTO friend_request (id, from_id, email, created_at, expires_at) VALUES (?1, ?2, 'a@example.test', ?3, ?4)", Id(1), Admin, Ms(-5), Ms(25));
            db.Execute("INSERT INTO friend_request (id, from_id, email, created_at, expires_at) VALUES (?1, ?2, 'old@example.test', ?3, ?4)", Id(2), Admin, Ms(-40), Ms(-10));
            db.Execute("INSERT INTO profile_offer (id, profile_id, from_id, email, created_at, expires_at) VALUES (?1, ?2, ?3, 'x@example.test', ?4, ?5)", Id(3), Kid, Ada, Ms(-5), Ms(25));
        });

        Assert.True(await replica.ReadAsync(db => FriendRows.RequestStands(db, Admin, "a@example.test", Now)));
        Assert.False(await replica.ReadAsync(db => FriendRows.RequestStands(db, Admin, "old@example.test", Now)));
        Assert.False(await replica.ReadAsync(db => FriendRows.RequestStands(db, Admin, "other@example.test", Now)));
        Assert.True(await replica.ReadAsync(db => FriendRows.OfferStands(db, Kid, "x@example.test", Now)));
        Assert.False(await replica.ReadAsync(db => FriendRows.OfferStands(db, Admin, "x@example.test", Now)));
    }
}
