using System.Globalization;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using RabbitEars.Core.Tests.Sync;
using static RabbitEars.Core.Tests.Sync.FriendRowsTests;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Settings;

public class FriendsTests
{
    private static readonly Guid RequestId = Guid.Parse("01a2cbfa-4444-7000-8000-000000000001");
    private static readonly Guid SentId = Guid.Parse("01a2cbfa-4444-7000-8000-000000000002");
    private static readonly Guid Sam = Cy;

    private readonly ManualTime time = new(Now);

    private async Task<(AppSession Session, FakeServer Server, FriendsViewModel Friends)> Friends(Network? network = null)
    {
        var (session, server, _) = await SettingsTests.Settings(time: time, network: network);
        await Commit(session.SignedIn!.Sync.Replica, db =>
        {
            Person(db, Sam, "Sam", color: "#AA3355");
            Person(db, Ada, "Ada", email: "ada@example.test");
            Person(db, Bo, "Bo");
            Request(db, RequestId, Sam, -2, 28);
            db.Execute("INSERT INTO friendship (a_id, b_id, created_at) VALUES (?1, ?2, ?3)", Admin, Ada, Ms(-12));
            db.Execute("INSERT INTO friendship (a_id, b_id, created_at) VALUES (?1, ?2, ?3)", Bo, Admin, Ms(-800));
            db.Execute("INSERT INTO friend_request (id, from_id, email, created_at, expires_at) VALUES (?1, ?2, 'robin@example.test', ?3, ?4)", SentId, Admin, Ms(-29), Ms(1));
        }, ("friendship", [Admin, Ada]));
        var friends = (FriendsViewModel)Screens.Create(new FriendsRoute(), session);
        await friends.AppearAsync();
        return (session, server, friends);
    }

    [Fact]
    public async Task RequestsEitherWayAndFriendsAreListedFromTheReplicaWithoutAskingTheServer()
    {
        var (_, server, friends) = await Friends();

        var request = Assert.Single(friends.Received);
        Assert.Equal(("Sam", "S", "#AA3355"), (request.Name, request.Initial, request.Color));
        Assert.Equal($"/api/v2/profiles/{Sam}/avatar", request.AvatarUrl);
        Assert.Equal(["Ada", "Bo"], friends.Friends.Select(f => f.Name));
        Assert.Equal(["Friends 12d", "Friends 2y"], friends.Friends.Select(f => f.Since));
        Assert.Equal("ada@example.test", friends.Friends[0].Email);
        Assert.Equal("Sent (1)", friends.SentTitle);
        Assert.Equal($"Sent {Day(Now.AddDays(-29))} · Expires {Day(Now.AddDays(1))}", Assert.Single(friends.Sent).Dates);
        Assert.Empty(server.Sent("GET", "/friend-requests"));
        Assert.Empty(server.Sent("GET", "/friends"));
    }

    [Fact]
    public async Task TheListsShowWithTheServerUnreachable()
    {
        var network = new Network();
        var (_, _, friends) = await Friends(network);
        network.Drop(Kit.Https);

        await friends.ReloadAsync();

        Assert.Equal(["Ada", "Bo"], friends.Friends.Select(f => f.Name));
        Assert.Single(friends.Received);
    }

    [Theory]
    [InlineData(204, null, null)]
    [InlineData(404, null, null)]
    [InlineData(409, FriendsText.NoLongerAdded, null)]
    public async Task AcceptingAsksTheServerAndDropsTheRequestWhateverItSays(int status, string? notice, string? error)
    {
        var (_, server, friends) = await Friends();
        server.On("POST", "/friend-requests/{id}/accept", _ => status == 204 ? FakeServer.Answer(204) : FakeServer.Refusal(status, "refused", "No."));

        await friends.AcceptCommand.ExecuteAsync(friends.Received[0]);

        Assert.Equal($"/friend-requests/{RequestId}/accept", Assert.Single(server.Sent("POST", "/friend-requests/{id}/accept")).Path);
        Assert.Equal((notice, error), (friends.Notice, friends.ActionError));
        await Kit.Until(() => friends.Received.Count == 0);
    }

    [Fact]
    public async Task AnAcceptTheServerFailsToTakeStaysListedWithItsError()
    {
        var (_, server, friends) = await Friends();
        server.On("POST", "/friend-requests/{id}/accept", _ => FakeServer.Refusal(500, "internal", "Broken."));

        await friends.AcceptCommand.ExecuteAsync(friends.Received[0]);

        Assert.Equal("Broken.", friends.ActionError);
        Assert.Single(friends.Received);

        server.Unreachable = true;
        await friends.AcceptCommand.ExecuteAsync(friends.Received[0]);
        Assert.Equal("Can’t reach that server.", friends.ActionError);
        Assert.Single(friends.Received);
    }

    [Fact]
    public async Task DecliningWithdrawingAndRemovingAreMadeAtOnceAndQueuedWithoutTheServer()
    {
        var (session, server, friends) = await Friends();

        await friends.DeclineCommand.ExecuteAsync(friends.Received[0]);
        await friends.WithdrawCommand.ExecuteAsync(friends.Sent[0]);
        await friends.RemoveCommand.ExecuteAsync(friends.Friends[0]);

        await Kit.Until(() => friends is { Received.Count: 0, Sent.Count: 0, Friends.Count: 1 });
        Assert.Null(friends.ActionError);
        var actions = await SettingsTests.SentActions(server, 3, time);
        Assert.Equal([("deleteFriendRequest", $"/friend-requests/{RequestId}"), ("deleteFriendRequest", $"/friend-requests/{SentId}"), ("deleteFriend", $"/friends/{Ada}")],
            actions.Select(a => (a.GetProperty("operationId").GetString()!, a.GetProperty("path").GetString()!)));
        Assert.Empty(server.Sent("DELETE", "/friend-requests/{id}"));
        Assert.Empty(server.Sent("DELETE", "/friends/{id}"));
    }

    [Fact]
    public async Task AChangeToTheHouseholdInTheReplicaReloadsAndAnyOtherDoesNot()
    {
        var (session, _, friends) = await Friends();
        var replica = session.SignedIn!.Sync.Replica;

        await Commit(replica, db => db.Execute("INSERT INTO friendship (a_id, b_id, created_at) VALUES (?1, ?2, ?3)", Admin, Sam, Ms(-1)), ("watch_state", [Admin, Guid.NewGuid()]));
        await Task.Delay(300);
        Assert.Equal(2, friends.Friends.Count);

        await Commit(replica, _ => { }, ("friendship", [Admin, Sam]));
        await Kit.Until(() => friends.Friends.Count == 3);
        Assert.Empty(friends.Received);
    }

    [Fact]
    public async Task ARequestIsSentByEmailAndTheAnswerNeverSaysWhoseItIs()
    {
        var (_, server, friends) = await Friends();
        var add = friends.CreateAddFriend();
        add.Email = "ada@";
        Assert.False(add.SendCommand.CanExecute(null));
        add.Email = " ada@example.test";

        server.On("POST", "/friend-requests", _ => FakeServer.Refusal(400, "invalid", "Bad."));
        await add.SendCommand.ExecuteAsync(null);
        Assert.Equal(FriendsText.InvalidEmail, add.Error);
        server.On("POST", "/friend-requests", _ => FakeServer.Refusal(429, "too_many_requests", "Slow down."));
        await add.SendCommand.ExecuteAsync(null);
        Assert.Equal(FriendsText.TooMany, add.Error);

        server.On("POST", "/friend-requests", _ => FakeServer.Answer(201, "{}"));
        await add.SendCommand.ExecuteAsync(null);
        Assert.True(add.Done, add.Error);
        Assert.Equal(FriendsText.Sent, friends.Notice);
        var posts = server.Sent("POST", "/friend-requests");
        Assert.Equal("ada@example.test", posts[2].Json.GetProperty("email").GetString());
        Assert.Equal('7', posts[2].Json.GetProperty("id").GetGuid().ToString()[14]);
    }

    [Fact]
    public async Task AnIdTheServerHasInUseIsRetriedOnceUnderANewOne()
    {
        var (_, server, friends) = await Friends();
        var add = friends.CreateAddFriend();
        add.Email = "ada@example.test";
        server.On("POST", "/friend-requests", _ => FakeServer.Refusal(409, "conflict", "In use."));

        await add.SendCommand.ExecuteAsync(null);

        var posts = server.Sent("POST", "/friend-requests");
        Assert.Equal(2, posts.Count);
        Assert.NotEqual(posts[0].Json.GetProperty("id").GetGuid(), posts[1].Json.GetProperty("id").GetGuid());
        Assert.True(add.Done, add.Error);
    }

    [Fact]
    public async Task ARequestSentWithTheServerUnreachableIsHeldAndQueued()
    {
        var network = new Network();
        var (session, _, friends) = await Friends(network);
        network.Drop(Kit.Https);
        var add = friends.CreateAddFriend();
        add.Email = "ada@example.test";

        await add.SendCommand.ExecuteAsync(null);

        Assert.True(add.Done, add.Error);
        Assert.Equal(FriendsText.Sent, friends.Notice);
        await Kit.Until(() => friends.Sent.Count == 2);
        var queued = Assert.Single(SyncKit.Queued(session.SignedIn!.Sync.Replica.Folder));
        Assert.Equal(("sendFriendRequest", "POST", "/friend-requests"), (queued.Operation, queued.Method, queued.Path));
    }

    [Fact]
    public async Task ARequestAlreadyStandingToTheEmailIsNotSentAgain()
    {
        var (_, server, friends) = await Friends();
        var add = friends.CreateAddFriend();
        add.Email = "robin@example.test";

        await add.SendCommand.ExecuteAsync(null);

        Assert.True(add.Done, add.Error);
        Assert.Empty(server.Sent("POST", "/friend-requests"));
        Assert.Single(friends.Sent);
    }

    [Theory]
    [InlineData("ada@example.test", true)]
    [InlineData("  ada@mail.example.test ", true)]
    [InlineData("ada@example", false)]
    [InlineData("ada example@test.com", false)]
    [InlineData("@example.test", false)]
    [InlineData("ada@.test", false)]
    public void AnEmailIsCheckedByItsShapeAlone(string email, bool valid) => Assert.Equal(valid, FriendsText.IsEmail(email));

    [Theory]
    [InlineData(0.5, "Friends today")]
    [InlineData(1, "Friends 1d")]
    [InlineData(364, "Friends 364d")]
    [InlineData(365, "Friends 1y")]
    [InlineData(800, "Friends 2y")]
    public void HowLongAFriendshipHasLasted(double days, string said)
    {
        var now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(said, FriendsText.Friendship(now.AddDays(-days), now));
    }

    private static string Day(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local).ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
}
