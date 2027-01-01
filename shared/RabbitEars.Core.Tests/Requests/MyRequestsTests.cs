using RabbitEars.Api.Models;
using RabbitEars.Core.Requests;
using RabbitEars.Core.Tests.Browse;
using RabbitEars.Core.Tests.Session;

namespace RabbitEars.Core.Tests.Requests;

public class MyRequestsTests
{
    private static string[] Mine() =>
    [
        Q.Made(5, "show", "processing", """{"number":1,"available":true},{"number":2,"available":false},{"number":3,"available":false}""", Q.Text("posterUrl", "/api/v2/artwork/p/5")),
        Q.Made(6, status: "declined", extra: Q.Text("reason", "Better edition soon.")),
        Q.Made(7),
    ];

    private static FakeServer Server(params string[] requests) => new FakeServer().Json("GET", "/requests", Q.Page(requests));

    [Fact]
    public async Task ItListsTheCallersOwnRequestsInTheServersOrderWithStatusCaptionSeasonsAndReason()
    {
        var server = Server(Mine());
        var mine = await Q.Shown(new MyRequestsViewModel(Q.SignIn(server)));

        Assert.Equal("true", B.Query(Assert.Single(server.Sent("GET", "/requests")), "mine"));
        Assert.Equal(["Title 5", "Title 6", "Title 7"], mine.Rows.Select(r => r.Title));
        var show = mine.Rows[0];
        Assert.Equal(("Processing", "TV · 2026", "1 of 3 seasons available", null, "/api/v2/artwork/p/5"), (show.Status, show.Caption, show.Seasons, show.Reason, show.Artwork));
        Assert.Equal(("Declined", "Better edition soon.", null), (mine.Rows[1].Status, mine.Rows[1].Reason, mine.Rows[1].Seasons));
        Assert.Equal("Requested", mine.Rows[2].Status);
        Assert.Equal(new RequestTitleRoute(TitleKind.Show, 5), show.Route);
        Assert.Null(mine.EmptyText);
    }

    [Fact]
    public async Task NoneSaysSo()
    {
        var mine = await Q.Shown(new MyRequestsViewModel(Q.SignIn(Server())));

        Assert.Equal("You have not requested anything yet.", mine.EmptyText);
        Assert.Empty(mine.Rows);
    }

    [Fact]
    public async Task AnAvailableRequestOpensTheLibraryPageOnceTheReplicaHoldsItElseItsOwnPage()
    {
        var server = Server(
            Q.Made(1, status: "available", extra: Q.Held(10)),
            Q.Made(2, status: "available", extra: Q.Held(11)),
            Q.Made(3, status: "pending", extra: Q.Held(10)));
        var signedIn = Q.SignIn(server);
        await R.Write(signedIn, db => R.Movie(db, 10, "One"));
        var mine = await Q.Shown(new MyRequestsViewModel(signedIn));

        Assert.Equal<Route>([new ItemRoute(B.Id(10)), new RequestTitleRoute(TitleKind.Movie, 2), new RequestTitleRoute(TitleKind.Movie, 3)], mine.Rows.Select(r => r.Route));
    }

    [Fact]
    public async Task WithdrawSendsTheOwnAskDeleteAndRemovesTheRowAtOnce()
    {
        var server = Server(Mine()).On("DELETE", "/requests/{id}", _ => FakeServer.Answer(204));
        var mine = await Q.Shown(new MyRequestsViewModel(Q.SignIn(server)));

        await mine.WithdrawCommand.ExecuteAsync(mine.Rows[2]);

        var sent = Assert.Single(server.Sent("DELETE", "/requests/{id}"));
        Assert.Equal(($"/requests/{Q.Id(7)}", "true"), (sent.Path, B.Query(sent, "withdraw")));
        Assert.Equal(["Title 5", "Title 6"], mine.Rows.Select(r => r.Title));
        Assert.Null(mine.ActionError);
    }

    [Fact]
    public async Task WithdrawingTheLastOneShowsTheEmptyLine()
    {
        var server = Server(Q.Made(7)).On("DELETE", "/requests/{id}", _ => FakeServer.Answer(204));
        var mine = await Q.Shown(new MyRequestsViewModel(Q.SignIn(server)));

        await mine.WithdrawCommand.ExecuteAsync(mine.Rows[0]);

        Assert.Equal("You have not requested anything yet.", mine.EmptyText);
    }

    [Fact]
    public async Task ADoublePressSendsOneWithdrawal()
    {
        var release = new TaskCompletionSource();
        var server = Server(Mine()).OnAsync("DELETE", "/requests/{id}", async _ =>
        {
            await release.Task;
            return FakeServer.Answer(204);
        });
        var mine = await Q.Shown(new MyRequestsViewModel(Q.SignIn(server)));
        var row = mine.Rows[2];

        var first = mine.WithdrawAsync(row);
        var second = mine.WithdrawAsync(row);
        release.SetResult();
        await Task.WhenAll(first, second);

        Assert.Single(server.Sent("DELETE", "/requests/{id}"));
    }

    [Fact]
    public async Task AWithdrawalTheServerRefusesKeepsTheRowSaysWhyAndReadsTheListAgain()
    {
        var server = Server(Mine()).On("DELETE", "/requests/{id}", _ => FakeServer.Refusal(404, "not_found", "Gone."));
        var mine = await Q.Shown(new MyRequestsViewModel(Q.SignIn(server)));

        await mine.WithdrawCommand.ExecuteAsync(mine.Rows[2]);

        Assert.Equal("Gone.", mine.ActionError);
        Assert.Equal(3, mine.Rows.Count);
        await Kit.Until(() => server.Sent("GET", "/requests").Count == 2);
    }

    [Fact]
    public async Task ARequestEventOfAnyChangeReadsTheListAgainKeepingTheRowsItStillHolds()
    {
        var status = "pending";
        var server = new FakeServer().On("GET", "/requests", _ => FakeServer.Answer(200, Q.Page(Q.Made(7, status: status), Q.Made(8))));
        var signedIn = Q.SignIn(server);
        var mine = await Q.Shown(new MyRequestsViewModel(signedIn));
        var kept = mine.Rows[1];

        status = "approved";
        Q.Heard(signedIn, "withdrawn");
        await Kit.Until(() => mine.Rows[0].Status == "Approved");

        Assert.Same(kept, mine.Rows[1]);
        Assert.False(mine.IsLoading);
    }
}
