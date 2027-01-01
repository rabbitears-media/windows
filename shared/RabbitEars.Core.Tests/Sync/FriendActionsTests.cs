using System.Text.Json;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Sync.CatalogRowsTests;
using static RabbitEars.Core.Tests.Sync.FriendRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>The adult's friend and offer writes: each applied to the replica and queued as the request the server replays.</summary>
public class FriendActionsTests
{
    private static readonly ManualTime Time = new(Now);

    private static ActionQueue Queue(Replica replica) =>
        new(replica, new FakeServer().Connect(), null, null, () => Task.Delay(Timeout.Infinite), Time);

    private static Guid Id(int n) => Guid.Parse($"01a2cbfa-7003-7000-8000-{n:D12}");

    /// <summary>The queued actions' touched rows, each as its table and key, in order.</summary>
    internal static List<string> Touched(string folder)
    {
        using var db = Sql.Connect(Path.Combine(folder, Replica.QueueName));
        return db.Rows("SELECT table_name, key1, key2, key3 FROM action_touch ORDER BY rowid",
            r => $"{r.GetString(0)} {string.Join(" ", Enumerable.Range(1, 3).Select(i => r.GetValue(i)).TakeWhile(v => v is not DBNull))}");
    }

    private static async Task<(Scratch Scratch, Replica Replica)> Adult()
    {
        var scratch = new Scratch();
        var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        await Seed(replica, db =>
        {
            Person(db, Ada, "Ada");
            Person(db, Bo, "Bo");
        });
        return (scratch, replica);
    }

    [Fact]
    public async Task ARequestSentIsHeldUnderItsClientIdForThirtyDaysAndQueuedWithItsEmail()
    {
        var (scratch, replica) = await Adult();
        using var _ = scratch;
        using var __ = replica;
        var heard = Heard(replica);

        await Queue(replica).SendFriendRequestAsync(Id(1), "robin@example.test", Admin);

        var sent = Assert.Single(await replica.ReadAsync(db => FriendRows.Sent(db, Admin, Now)));
        Assert.Equal((Id(1), "robin@example.test", Now, Now.AddDays(30)), (sent.Id, sent.Email, sent.CreatedAt, sent.ExpiresAt));
        var (operation, method, path, body) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("sendFriendRequest", "POST", "/friend-requests"), (operation, method, path));
        using var json = JsonDocument.Parse(body!);
        Assert.Equal((Id(1), "robin@example.test"), (json.RootElement.GetProperty("id").GetGuid(), json.RootElement.GetProperty("email").GetString()));
        Assert.Equal([$"friend_request {Id(1)}"], Touched(scratch.Folder));
        var change = Assert.Single(heard);
        Assert.Equal(ReplicaGroup.Household, change.Group);
        Assert.True(change.Names("friend_request", new RowKey(Id(1))));
    }

    [Fact]
    public async Task WithdrawingARequestDeletesItAndQueuesTheDelete()
    {
        var (scratch, replica) = await Adult();
        using var _ = scratch;
        using var __ = replica;
        await Seed(replica, db => db.Execute("INSERT INTO friend_request (id, from_id, email, created_at, expires_at) VALUES (?1, ?2, 'a@example.test', ?3, ?4)", Id(1), Admin, Ms(-1), Ms(29)));

        await Queue(replica).WithdrawFriendRequestAsync(Id(1), Admin);

        Assert.Empty(await replica.ReadAsync(db => FriendRows.Sent(db, Admin, Now)));
        var (operation, method, path, _) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("deleteFriendRequest", "DELETE", $"/friend-requests/{Id(1)}"), (operation, method, path));
        Assert.Equal([$"friend_request {Id(1)}"], Touched(scratch.Folder));
    }

    [Fact]
    public async Task DecliningARequestHidesItByADeclineRowAndLeavesTheRequestRow()
    {
        var (scratch, replica) = await Adult();
        using var _ = scratch;
        using var __ = replica;
        await Seed(replica, db => Request(db, Id(1), Ada, -1, 29));
        var queue = Queue(replica);

        await queue.DeclineFriendRequestAsync(Id(1), Admin);
        await queue.DeclineFriendRequestAsync(Id(1), Admin);

        Assert.Empty(await replica.ReadAsync(db => FriendRows.Received(db, Admin, Now)));
        Assert.Equal(1L, await replica.ReadAsync(db => db.Long("SELECT count(*) FROM friend_request_in")));
        Assert.Equal(1L, await replica.ReadAsync(db => db.Long("SELECT count(*) FROM friend_request_decline WHERE account_id = ?1 AND request_id = ?2 AND created_at = ?3", Admin, Id(1), Now.ToUnixTimeMilliseconds())));
        Assert.All(Queued(scratch.Folder), a => Assert.Equal(("deleteFriendRequest", "DELETE", $"/friend-requests/{Id(1)}"), (a.Operation, a.Method, a.Path)));
        Assert.Equal([$"friend_request_decline {Admin} {Id(1)}"], Touched(scratch.Folder).Distinct());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RemovingAFriendDeletesTheOnePairStoredInByteOrderWhicheverWayItIsAskedFrom(bool fromLower)
    {
        var (scratch, replica) = await Adult();
        using var _ = scratch;
        using var __ = replica;
        var (low, high) = string.CompareOrdinal(Admin.ToString(), Bo.ToString()) < 0 ? (Admin, Bo) : (Bo, Admin);
        var (me, friend) = fromLower ? (low, high) : (high, low);
        await Seed(replica, db => db.Execute("INSERT INTO friendship (a_id, b_id, created_at) VALUES (?1, ?2, ?3)", low, high, Ms(-1)));

        await Queue(replica).DeleteFriendAsync(friend, me);

        Assert.Equal(0L, await replica.ReadAsync(db => db.Long("SELECT count(*) FROM friendship")));
        var (operation, method, path, _) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("deleteFriend", "DELETE", $"/friends/{friend}"), (operation, method, path));
        Assert.Equal([$"friendship {low} {high}"], Touched(scratch.Folder));
    }

    [Fact]
    public async Task AnOfferSentStandsAmongTheHouseholdsAndIsQueuedWithItsProfileAndEmail()
    {
        var (scratch, replica) = await Adult();
        using var _ = scratch;
        using var __ = replica;

        await Queue(replica).SendProfileOfferAsync(Id(1), Kid, "robin@example.test", Admin);

        var sent = Assert.Single(await replica.ReadAsync(db => FriendRows.OffersSent(db, Now)));
        Assert.Equal((Id(1), "robin@example.test", "Kit", Now, Now.AddDays(30)), (sent.Id, sent.Email, sent.ProfileName, sent.CreatedAt, sent.ExpiresAt));
        Assert.Equal((true, Admin, Now.ToUnixTimeMilliseconds()), await replica.ReadAsync(db => db.Rows(
            "SELECT o.household_id = m.household_id, o.from_id, o.modified_at FROM profile_offer o, replica_meta m",
            r => (r.GetBoolean(0), Sql.Id((byte[])r.GetValue(1)), r.GetInt64(2))).Single()));
        var (operation, method, path, body) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("sendProfileOffer", "POST", "/household/offers"), (operation, method, path));
        using var json = JsonDocument.Parse(body!);
        Assert.Equal((Id(1), Kid, "robin@example.test"), (json.RootElement.GetProperty("id").GetGuid(), json.RootElement.GetProperty("profileId").GetGuid(), json.RootElement.GetProperty("email").GetString()));
        Assert.Equal([$"profile_offer {Id(1)}"], Touched(scratch.Folder));
    }

    [Fact]
    public async Task WithdrawingAnOfferDeletesItAndDecliningOneHidesItByADeclineRow()
    {
        var (scratch, replica) = await Adult();
        using var _ = scratch;
        using var __ = replica;
        await Seed(replica, db =>
        {
            db.Execute("INSERT INTO profile_offer (id, profile_id, from_id, email, created_at, expires_at) VALUES (?1, ?2, ?3, 'x@example.test', ?4, ?5)", Id(1), Kid, Admin, Ms(-1), Ms(29));
            Person(db, Fay, "Fay", kind: "kid");
            Offer(db, Id(2), Fay, Ada, -1, 29);
        });
        var queue = Queue(replica);

        await queue.WithdrawProfileOfferAsync(Id(1), Admin);
        await queue.DeclineProfileOfferAsync(Id(2), Admin);

        Assert.Empty(await replica.ReadAsync(db => FriendRows.OffersSent(db, Now)));
        Assert.Empty(await replica.ReadAsync(db => FriendRows.OffersReceived(db, Admin, Now)));
        Assert.Equal(1L, await replica.ReadAsync(db => db.Long("SELECT count(*) FROM profile_offer_in")));
        Assert.Equal([("deleteProfileOffer", "DELETE", $"/household/offers/{Id(1)}"), ("deleteProfileOffer", "DELETE", $"/household/offers/{Id(2)}")],
            Queued(scratch.Folder).Select(a => (a.Operation, a.Method, a.Path)));
        Assert.Equal([$"profile_offer {Id(1)}", $"profile_offer_decline {Admin} {Id(2)}"], Touched(scratch.Folder));
    }
}
