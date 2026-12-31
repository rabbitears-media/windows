using System.Globalization;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Tests.Session;

namespace RabbitEars.Core.Tests.Settings;

public class FriendsTests
{
    private const string RequestId = "01a2cbfa-4444-7000-8000-000000000001";
    private const string SentId = "01a2cbfa-4444-7000-8000-000000000002";
    private const string FriendId = "01a2cbfa-5555-7000-8000-000000000001";

    private const string Requests = $$"""
        {"incoming":[{"id":"{{RequestId}}","fromName":"Sam","fromProfileId":"01a2cbfa-5555-7000-8000-000000000009","fromColor":"#AA3355",
          "createdAt":"2026-12-30T12:00:00Z","expiresAt":"2027-01-29T12:00:00Z"}],
         "outgoing":[{"id":"{{SentId}}","email":"robin@example.test","createdAt":"2026-12-01T12:00:00Z","expiresAt":"2026-12-31T12:00:00Z"}]}
        """;

    private static async Task<(FakeServer Server, FriendsViewModel Friends)> Friends()
    {
        var (session, server, _) = await SettingsTests.Settings(time: new ManualTime());
        server.Json("GET", "/friend-requests", Requests).On("GET", "/friends", sent => sent.Query.Contains("offset=0")
            ? FakeServer.Answer(200, $$"""{"items":[{"id":"{{FriendId}}","name":"Ada","kind":"adult","email":"ada@example.test","friendsSince":"2026-12-19T12:00:00Z"}],"nextOffset":1}""")
            : FakeServer.Answer(200, """{"items":[{"id":"01a2cbfa-5555-7000-8000-000000000002","name":"Bo","kind":"adult","friendsSince":"2024-12-01T12:00:00Z"}]}"""));
        var friends = (FriendsViewModel)Screens.Create(new FriendsRoute(), session);
        await friends.AppearAsync();
        return (server, friends);
    }

    [Fact]
    public async Task RequestsEitherWayAndEveryPageOfFriendsAreListed()
    {
        var (server, friends) = await Friends();

        var request = Assert.Single(friends.Received);
        Assert.Equal(("Sam", "S", "#AA3355"), (request.Name, request.Initial, request.Color));
        Assert.Equal(["Ada", "Bo"], friends.Friends.Select(f => f.Name));
        Assert.Equal(["Friends 12d", "Friends 2y"], friends.Friends.Select(f => f.Since));
        Assert.Equal("ada@example.test", friends.Friends[0].Email);
        Assert.Equal("Sent (1)", friends.SentTitle);
        Assert.Equal($"Sent {Day("2026-12-01T12:00:00Z")} · Expires {Day("2026-12-31T12:00:00Z")}", Assert.Single(friends.Sent).Dates);
        Assert.Equal(["?limit=200&offset=0", "?limit=200&offset=1"], server.Sent("GET", "/friends").Select(s => s.Query));
    }

    [Fact]
    public async Task ARequestIsAnsweredAndAFriendRemoved()
    {
        var (server, friends) = await Friends();
        var request = friends.Received[0];

        server.On("POST", "/friend-requests/{id}/accept", _ => FakeServer.Refusal(409, "conflict", "No."));
        await friends.AcceptCommand.ExecuteAsync(request);
        Assert.Equal($"/friend-requests/{RequestId}/accept", Assert.Single(server.Sent("POST", "/friend-requests/{id}/accept")).Path);
        Assert.Equal(FriendsText.NoLongerAdded, friends.Notice);

        server.On("POST", "/friend-requests/{id}/accept", _ => FakeServer.Refusal(404, "not_found", "Gone."));
        await friends.AcceptCommand.ExecuteAsync(request);
        Assert.Null(friends.ActionError);

        server.On("DELETE", "/friend-requests/{id}", _ => FakeServer.Answer(204)).On("DELETE", "/friends/{id}", _ => FakeServer.Answer(204));
        await friends.DeclineCommand.ExecuteAsync(request);
        await friends.WithdrawCommand.ExecuteAsync(friends.Sent[0]);
        await friends.RemoveCommand.ExecuteAsync(friends.Friends[0]);
        Assert.Equal([$"/friend-requests/{RequestId}", $"/friend-requests/{SentId}"], server.Sent("DELETE", "/friend-requests/{id}").Select(s => s.Path));
        Assert.Equal($"/friends/{FriendId}", Assert.Single(server.Sent("DELETE", "/friends/{id}")).Path);

        server.On("DELETE", "/friends/{id}", _ => FakeServer.Refusal(500, "internal", "Broken."));
        await friends.RemoveCommand.ExecuteAsync(friends.Friends[0]);
        Assert.Equal("Broken.", friends.ActionError);
    }

    [Fact]
    public async Task ARequestIsSentByEmailAndTheAnswerNeverSaysWhoseItIs()
    {
        var (server, friends) = await Friends();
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
        Assert.True(add.Done);
        Assert.Equal(FriendsText.Sent, friends.Notice);
        Assert.Equal("ada@example.test", server.Sent("POST", "/friend-requests")[2].Json.GetProperty("email").GetString());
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

    private static string Day(string at) =>
        TimeZoneInfo.ConvertTime(DateTimeOffset.Parse(at, CultureInfo.InvariantCulture), TimeZoneInfo.Local).ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
}
