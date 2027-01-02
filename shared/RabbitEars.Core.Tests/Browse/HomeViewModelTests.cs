using System.Text.Json;
using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Playback;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Browse;

public class HomeViewModelTests
{
    private static string Entry(string item, string? state = null, string? extra = null) =>
        $$"""{"item":{{item}}{{(state is null ? "" : ",\"watchState\":" + state)}}{{(extra is null ? "" : "," + extra)}}}""";

    private static string Video(int n, string fields = "") => $$"""{"video":{"id":"{{B.Id(n)}}","title":"A video","channelTitle":"Chan"{{fields}}""" + "}}";

    private static string Home(params string[] rows) => $$"""{"rows":[{{string.Join(",", rows)}}]}""";

    private static string Row(string kind, string entries, string? occasion = null) =>
        $$"""{"kind":"{{kind}}","entries":[{{entries}}]{{(occasion is null ? "" : ",\"occasion\":" + occasion)}}}""";

    private static readonly Me Adult = new() { ActiveProfileId = Admin, Profiles = [new Account { Id = Admin, Name = "Me", Kind = AccountKind.Adult }] };

    /// <summary>The admin signed in, with titles B.Id(n) of each n in the replica for it to open.</summary>
    private static SignedIn SignIn(FakeServer server, TimeProvider? time = null, params int[] titles) => SignIn(server, time, null, titles);

    private static SignedIn SignIn(FakeServer server, TimeProvider? time, string[]? features, params int[] titles)
    {
        var signedIn = server.SignIn(Adult, features, time: time);
        Write(signedIn, db =>
        {
            foreach (var n in titles) Title(db, n);
        }).Wait();
        return signedIn;
    }

    private static void Title(SqliteConnection db, int n, string kind = "movie") =>
        db.Execute("INSERT INTO item (id, library_id, kind, parsed_title, added_at, audience, shown_audience) SELECT ?1, library_id, ?2, ?3, 0, 'adults', 'adults' FROM item WHERE id = ?4",
            B.Id(n), kind, $"Title {n}", Started);

    private static void State(SqliteConnection db, int item, long positionMs, long changedAt) =>
        db.Execute($"""
            INSERT OR REPLACE INTO {ReplicaPeople.Stored("watch_state")} (account_id, item_id, position_ms, watched, play_count, last_played_at, changed_at)
            VALUES (?1, ?2, ?3, 0, 0, ?4, ?4)
            """, Admin, B.Id(item), positionMs, changedAt);

    private static Task Write(SignedIn signedIn, Action<SqliteConnection> body, params (string Table, object[] Key)[] changed) =>
        signedIn.Sync.Replica.WriteAsync(db =>
        {
            body(db);
            var changes = new ReplicaChanges();
            foreach (var (table, key) in changed) changes.Add(table, new RowKey(key));
            return (0, changes);
        });

    private static (string Table, object[] Key) Watch(int item) => ("watch_state", [Admin, B.Id(item)]);

    private static (FakeServer, HomeViewModel) Screen(string home, params int[] titles)
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", home);
        return (server, new HomeViewModel(SignIn(server, null, titles), new HomeRoute()));
    }

    private static IReadOnlyList<Sent> Reads(FakeServer server) => server.Sent("GET", "/profiles/{id}/home");

    private static Card Tile(int item) => new(B.Id(item).ToString(), "Tile", null, null, CardShape.Landscape, 0, new ItemRoute(B.Id(item)));

    private static readonly string Lantern = Home(Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000))));

    [Fact]
    public async Task ShowsTheHeroAndEachRowInTheServersOrderWithAppleWording()
    {
        var full = Home(
            Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000, edition: 77)) + "," + Entry(B.Movie(11, "Second"), B.State(11, positionMs: 60_000))),
            Row("next_up", Entry(B.Episode(20, 21, 22, 2, "Pilot"))),
            Row("occasion", Entry(B.Movie(30, "Pumpkin")), $$"""{"id":"{{B.Id(500)}}","name":"Halloween","headline":"Spooky season"}"""),
            Row("recently_added", Entry(B.Movie(40, "Fresh"))),
            Row("holograms", Entry(B.Movie(41, "Ignored"))),
            Row("new_videos", Video(50)));
        var (_, home) = Screen(full, 10, 11, 20, 30, 40, 41, 50);
        await home.AppearAsync();

        Assert.Null(home.Error);
        Assert.Equal("Lantern", home.Hero!.Title);
        Assert.Equal(0.1, home.Hero.Progress!.Value, 3);
        Assert.Equal(B.Id(77), home.Hero.Resume.EditionId);
        Assert.Null(home.Hero.Resume.PositionMs);
        Assert.Equal(["Second"], home.AlsoInProgress.Select(c => c.Title));
        Assert.Equal(["Next up", "Spooky season", "Recently added", "New from your channels"], home.Shelves.Select(s => s.Title));
        var occasion = home.Shelves[1];
        Assert.Equal(new OccasionRoute(B.Id(500)), occasion.SeeAll);
        Assert.Equal("See all Halloween", occasion.SeeAllLabel);
        Assert.False(home.IsEmpty);
    }

    [Fact]
    public async Task ACollectionMovieResumesInItsCollectionAndSaysWhereItIs()
    {
        var entry = Entry(B.Movie(10, "Part Two"), B.State(10, positionMs: 600_000, edition: 77),
            $$""" "collection":{"id":"{{B.Id(600)}}","name":"Saga"},"collectionProgress":{"status":"resuming","index":1,"count":3}""");
        var (_, home) = Screen(Home(Row("continue_watching", entry)), 10);
        await home.AppearAsync();

        Assert.Null(home.Error);
        Assert.Equal("2 of 3 in Saga", home.Hero!.ContainerLine);
        Assert.Equal(B.Id(600), home.Hero.Resume.CollectionId);
        Assert.Equal(B.Id(77), home.Hero.Resume.EditionId);
    }

    [Fact]
    public async Task NothingToShowIsSaidSo()
    {
        var (_, home) = Screen(Home());
        await home.AppearAsync();
        Assert.True(home.IsEmpty);
        Assert.Null(home.Hero);
    }

    [Fact]
    public async Task AHeroVideosDetailsOpensItsPageNotThePlayer()
    {
        var video = Video(50, ",\"positionMs\":60000,\"durationMs\":600000");
        var (_, home) = Screen(Home(Row("continue_watching", video)), 50);
        await home.AppearAsync();

        Assert.Equal(new VideoRoute(B.Id(50)), home.Hero!.Details);
        Assert.Equal(B.Id(50), home.Hero.Resume.ItemId);
    }

    [Fact]
    public async Task AlsoInProgressShowsAtMostThreeBesideTheHero()
    {
        var entries = string.Join(",", Enumerable.Range(10, 6).Select(n => Entry(B.Movie(n, $"Movie {n}"), B.State(n, positionMs: 60_000))));
        var (_, home) = Screen(Home(Row("continue_watching", entries)), 10, 11, 12, 13, 14, 15);
        await home.AppearAsync();

        Assert.Equal("Movie 10", home.Hero!.Title);
        Assert.Equal(["Movie 11", "Movie 12", "Movie 13"], home.AlsoInProgress.Select(c => c.Title));
    }

    [Fact]
    public async Task AlsoInProgressNamesTheShowOrChannelOverWhatIsLeft()
    {
        var episode = Entry(B.Episode(21, 22, 23, 4, "Half Loop"), B.State(21, positionMs: 600_000), $"\"show\":{B.Show(23, "Severance")}");
        var video = Video(50, ",\"durationMs\":600000,\"watched\":false,\"positionMs\":300000");
        var (_, home) = Screen(Home(Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000)) + "," + episode + "," + video)), 10, 21, 50);
        await home.AppearAsync();

        Assert.Equal([("Severance", "S1 E4 · Half Loop · 20m left"), ("Chan", "A video · 5m left")], home.AlsoInProgress.Select(c => (c.Title, c.Subtitle)));
    }

    [Fact]
    public async Task NextUpCaptionsAVideoAsItsPageDoesAndNamesItsContainerInstead()
    {
        var video = Video(50, ",\"durationMs\":600000");
        var (_, home) = Screen(Home(Row("next_up", video)), 50);
        await home.AppearAsync();

        Assert.Equal(Words.Join(TimeText.Duration(600_000), "Chan"), home.Shelves.Single().Cards.Single().Subtitle);
    }

    [Fact]
    public async Task OnNowDrawsEachStationAsATileWithItsArtLinesAndProgress()
    {
        var now = DateTimeOffset.Parse("2026-12-31T12:00:00Z");
        string Program(int n, string title, DateTimeOffset starts) =>
            $$$"""{"startsAt":"{{{starts:O}}}","endsAt":"{{{starts.AddMinutes(20):O}}}","durationMs":1200000,"item":{{{B.Movie(n, title, extra: $"\"backdropUrl\":\"/art/{n}\"")}}}}""";
        string Station(int n, string name, string kind, string onAir) =>
            $$$"""{"station":{"id":"{{{B.Id(n)}}}","name":"{{{name}}}","kind":"{{{kind}}}","smart":true,"onAir":{{{onAir}}}}}""";
        var playing = $$$"""{"status":"on_air","positionMs":300000,"now":{{{Program(60, "Cosmos", now.AddMinutes(-5))}}},"next":{{{Program(61, "Brain", now.AddMinutes(15))}}}}""";
        var music = """{"status":"on_air","positionMs":0,"now":{"startsAt":"2026-12-31T11:55:00Z","endsAt":"2026-12-31T12:05:00Z","durationMs":600000,"song":{"title":"Song","artistName":"Artist","posterUrl":"/art/song"}}}""";
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Home(Row("on_now", Station(800, "Blender Cinema", "movies", playing) + "," + Station(801, "Focus", "music", music))));
        var home = new HomeViewModel(SignIn(server, new ManualTime(now), 60, 61), new HomeRoute());
        await home.AppearAsync();

        var tiles = home.Shelves.Single().Stations!;
        Assert.Equal(["Movies: Blender Cinema", "Music: Focus"], tiles.Select(t => t.Card.Title));
        Assert.Equal(["On now: Cosmos\nNext: Brain at 12:15 PM", "On now: Song · Artist"], tiles.Select(t => t.Card.Subtitle));
        Assert.Equal(["/art/60", "/art/song"], tiles.Select(t => t.Card.Artwork));
        Assert.Equal([CardShape.Landscape, CardShape.Square], tiles.Select(t => t.Card.Shape));
        Assert.Equal(new double?[] { 0.25, 0 }, tiles.Select(t => t.Progress));
        Assert.Equal(home.Shelves.Single().Cards, tiles.Select(t => t.Card));
    }

    [Fact]
    public async Task HomeShowsWhatTheReplicaHasOfTheAnswersTitlesAndNoMore()
    {
        var hologram = B.Movie(12, "Hologram").Replace("\"kind\":\"movie\"", "\"kind\":\"hologram\"");
        var (_, home) = Screen(Home(
            Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000)) + "," + Entry(B.Movie(11, "Gone"), B.State(11, positionMs: 60_000))),
            Row("next_up", Entry(B.Movie(13, "Also gone"))),
            Row("recently_added", Entry(hologram) + "," + Entry(B.Movie(40, "Fresh")))), 10, 12, 40);
        await home.AppearAsync();

        Assert.Equal("Lantern", home.Hero!.Title);
        Assert.Empty(home.AlsoInProgress);
        Assert.Equal(["Recently added"], home.Shelves.Select(s => s.Title));
        Assert.Equal(["Fresh"], home.Shelves[0].Cards.Select(c => c.Title));
    }

    [Fact]
    public async Task TheReplicasNewerWatchStateStandsOverTheAnswersAndAVideosAlwaysDoes()
    {
        var old = "\"changedAt\":\"2026-01-01T00:00:00Z\"";
        var video = Video(50, ",\"durationMs\":600000,\"watched\":false,\"positionMs\":0");
        var signedIn = SignIn(new FakeServer().Json("GET", "/profiles/{id}/home", Home(
            Row("continue_watching", Entry(B.Movie(10, "Lantern"), $$"""{"itemId":"{{B.Id(10)}}","watched":false,"positionMs":600000,{{old}}}""") + "," + Entry(B.Movie(11, "Newer"), $$"""{"itemId":"{{B.Id(11)}}","watched":false,"positionMs":60000,"changedAt":"2099-01-01T00:00:00Z"}""")),
            Row("new_videos", video))), null, 10, 11, 50);
        await Write(signedIn, db =>
        {
            State(db, 10, 1_200_000, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds());
            State(db, 11, 120_000, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds());
            State(db, 50, 300_000, 1);
        });
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();

        Assert.Equal(0.2, home.Hero!.Progress!.Value, 3);
        Assert.Contains(TimeText.Left(99 * 60_000L), Assert.Single(home.AlsoInProgress).Subtitle);
        Assert.Equal(WatchSteps.Title(false, 300_000, 600_000), home.Shelves.Single().Cards.Single().WatchStep);
    }

    [Fact]
    public async Task AnUnsentHomeRowEditArrangesEveryAnswer()
    {
        var all = Home(
            Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000))),
            Row("next_up", Entry(B.Episode(20, 21, 22, 2, "Pilot"))),
            Row("occasion", Entry(B.Movie(30, "Pumpkin")), $$"""{"id":"{{B.Id(500)}}","name":"Halloween","headline":"Spooky season"}"""),
            Row("recently_added", Entry(B.Movie(40, "Fresh"))));
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", all);
        var signedIn = SignIn(server, null, 10, 20, 30, 40);
        await Write(signedIn, db =>
        {
            db.Execute($"INSERT INTO {ReplicaPeople.Stored("home_row")} (account_id, kind, position, enabled) VALUES (?1, 'recently_added', 0, 1)", Admin);
            db.Execute($"INSERT INTO {ReplicaPeople.Stored("home_row")} (account_id, kind, position, enabled) VALUES (?1, 'next_up', 1, 0)", Admin);
        });
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();

        Assert.NotNull(home.Hero);
        Assert.Equal(["Recently added", "Spooky season"], home.Shelves.Select(s => s.Title));
    }

    [Fact]
    public async Task TheLastAnswerShowsAtOnceWhenTheServerDoesNotAnswer()
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Home(
            Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000))),
            Row("recently_added", Entry(B.Movie(40, "Fresh")))));
        var signedIn = SignIn(server, null, 10, 40);
        var first = new HomeViewModel(signedIn, new HomeRoute());
        await first.AppearAsync();

        server.On("GET", "/profiles/{id}/home", _ => throw new HttpRequestException("Unreachable."));
        var next = new HomeViewModel(signedIn, new HomeRoute());
        await next.AppearAsync();

        Assert.Null(next.Error);
        Assert.Equal("Lantern", next.Hero!.Title);
        Assert.Equal(["Recently added"], next.Shelves.Select(s => s.Title));
        await B.Until(() => Reads(server).Count == 2);
        Assert.False(next.IsEmpty);
    }

    [Fact]
    public async Task KeptRowsAreReadyForALaunchOnceTheServerAnswersOrAfterWaitingThreeSecondsForIt()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Lantern);
        var signedIn = SignIn(server, time, 10);
        var first = new HomeViewModel(signedIn, new HomeRoute());
        await first.AppearAsync();
        Assert.True(first.Ready);

        var answer = new TaskCompletionSource<HttpResponseMessage>();
        server.OnAsync("GET", "/profiles/{id}/home", _ => answer.Task);
        var next = new HomeViewModel(signedIn, new HomeRoute());
        await next.AppearAsync();
        Assert.Equal("Lantern", next.Hero!.Title);
        await B.Until(() => Reads(server).Count == 2);
        time.Advance(LaunchProgress.Fresh - TimeSpan.FromMilliseconds(1));
        Assert.False(next.Ready);
        time.Advance(TimeSpan.FromMilliseconds(1));
        await B.Until(() => next.Ready);
        answer.SetResult(FakeServer.Answer(200, Lantern));
    }

    [Fact]
    public async Task WithNothingKeptAndNoServerHomeIsEmptyWithoutAnError()
    {
        // A timeout reaches the caller as a cancellation.
        var server = new FakeServer().On("GET", "/profiles/{id}/home", _ => throw new TaskCanceledException("Timed out."));
        var home = new HomeViewModel(SignIn(server), new HomeRoute());
        await home.AppearAsync();

        Assert.Null(home.Error);
        Assert.True(home.IsEmpty);
        Assert.True(home.Ready);
    }

    [Fact]
    public async Task ADismissTakesEffectAtOnceInTheReplicaAndIsQueuedForTheServer()
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Lantern);
        var signedIn = SignIn(server, null, 10);
        await Write(signedIn, db => State(db, 10, 600_000, 1));
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();
        Assert.NotNull(home.Hero!.Progress);

        await home.DismissCommand.ExecuteAsync(Tile(10));

        Assert.Null(home.Notice);
        Assert.Equal(0L, await signedIn.Sync.Replica.ReadAsync(db => db.Long("SELECT position_ms FROM watch_state WHERE account_id = ?1 AND item_id = ?2", Admin, B.Id(10))));
        var (operation, method, path, _) = Assert.Single(Queued(signedIn.Sync.Replica.Folder));
        Assert.Equal(("dismissWatchState", "DELETE"), (operation, method));
        Assert.StartsWith($"/profiles/{Admin}/watch-state/{B.Id(10)}/position?at=", path);
        Assert.Empty(server.Sent("DELETE", "/profiles/{id}/watch-state/{id}/position"));
        // The tile goes at once, and stays gone while the server's answer, which holds it until the dismissal reaches it, still lists it.
        Assert.Null(home.Hero);
        await B.Until(() => Reads(server).Count == 2);
        Assert.Contains("rows=continue_watching", Reads(server)[1].Query);
        Assert.Null(home.Hero);
    }

    private static readonly string TwoRows = Home(
        Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000))),
        Row("next_up", Entry(B.Movie(20, "Pilot")) + "," + Entry(B.Movie(21, "Second"))));

    [Fact]
    public async Task ADismissedNextUpTileLeavesItsRowAtOnceAndStaysGoneWhileTheServerStillListsIt()
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", TwoRows);
        var signedIn = SignIn(server, null, ["show-runs"], 10, 20, 21);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();
        Assert.Equal(["Pilot", "Second"], home.Shelves.Single().Cards.Select(c => c.Title));

        await home.DismissCommand.ExecuteAsync(Tile(20));

        Assert.Equal(["Second"], home.Shelves.Single().Cards.Select(c => c.Title));
        Assert.Equal("dismissWatchState", Assert.Single(Queued(signedIn.Sync.Replica.Folder)).Operation);
        // The answer read again still lists it, as the queue has not reached the server.
        await Write(signedIn, _ => { }, Watch(20));
        await B.Until(() => Reads(server).Count >= 2);
        Assert.Equal(["Second"], home.Shelves.Single().Cards.Select(c => c.Title));
    }

    [Fact]
    public async Task ADismissedTitleComesBackOnceAnAnswerNoLongerListsItAndItIsPlayedAgain()
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", TwoRows);
        var signedIn = SignIn(server, null, ["show-runs"], 10, 20, 21, 22);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();
        await home.DismissCommand.ExecuteAsync(Tile(20));
        // Its own watch change reads Home again, and the answer, which the queue has not reached, still lists it.
        await B.Until(() => Reads(server).Count == 2);

        server.Json("GET", "/profiles/{id}/home", Home(Row("next_up", Entry(B.Movie(21, "Second")) + "," + Entry(B.Movie(22, "Third")))));
        await Write(signedIn, _ => { }, Watch(21));
        await B.Until(() => home.Shelves.SingleOrDefault()?.Cards.Count == 2 && home.Shelves[0].Cards[1].Title == "Third");

        server.Json("GET", "/profiles/{id}/home", Home(Row("next_up", Entry(B.Movie(20, "Pilot")) + "," + Entry(B.Movie(21, "Second")))));
        await Write(signedIn, _ => { }, Watch(21));
        await B.Until(() => home.Shelves.SingleOrDefault()?.Cards.Select(c => c.Title).SequenceEqual(["Pilot", "Second"]) == true);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    public async Task TheMenuOfAContinueWatchingTileAlwaysOffersDismissAndOfANextUpTileOnlyWithRuns(bool runs, bool continues, bool nextUp)
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Home(
            Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000)) + "," + Entry(B.Movie(11, "Second"), B.State(11, positionMs: 60_000))),
            Row("next_up", Entry(B.Movie(20, "Pilot"))), Row("recently_added", Entry(B.Movie(40, "Fresh")))));
        var signedIn = SignIn(server, null, runs ? ["show-runs"] : null, 10, 11, 20, 40);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();
        bool Offers(ItemMenu? menu) => menu!.Sections.SelectMany(s => s).Any(e => e.Action == MenuAction.Dismiss);

        Assert.Equal(continues, Offers(await ItemMenu.ReadAsync(signedIn, home.AlsoInProgress.Single(), home)));
        Assert.True(Offers(await ItemMenu.ReadAsync(signedIn, home.Hero, home)));
        Assert.Equal(nextUp, Offers(await ItemMenu.ReadAsync(signedIn, Tile(20), home)));
        Assert.False(Offers(await ItemMenu.ReadAsync(signedIn, Tile(40), home)));
    }

    [Fact]
    public async Task DismissInAMenuQueuesItWithEndRunsAndTakesTheTileAway()
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", TwoRows);
        var signedIn = SignIn(server, null, ["show-runs"], 10, 20, 21);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();
        var menu = await ItemMenu.ReadAsync(signedIn, Tile(20), home);

        Assert.Null(await menu!.RunAsync(menu.Sections.SelectMany(s => s).Single(e => e.Action == MenuAction.Dismiss)));

        Assert.Contains("endRuns=true", Assert.Single(Queued(signedIn.Sync.Replica.Folder)).Path);
        Assert.Equal(["Second"], home.Shelves.Single().Cards.Select(c => c.Title));
    }

    [Fact]
    public async Task AWatchChangeToAShownTitleRereadsOnlyTheWatchingRowsAndKeepsThemForTheNextLaunch()
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Home(
            Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000))),
            Row("recently_added", Entry(B.Movie(40, "Fresh")))));
        var signedIn = SignIn(server, null, 10, 40);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();
        server.Json("GET", "/profiles/{id}/home", Home(Row("continue_watching", Entry(B.Movie(10, "Lantern"), B.State(10, positionMs: 1_200_000)))));

        await Write(signedIn, _ => { }, Watch(10));

        await B.Until(() => home.Hero?.Progress > 0.15);
        Assert.Contains("rows=continue_watching", Reads(server).Last().Query);
        Assert.Equal(["Recently added"], home.Shelves.Select(s => s.Title));
        var kept = await HomeAnswer.DecodeAsync(signedIn.Sync.Replica.Kept(HomeAnswer.Key(Admin, signedIn.ServerIdentity)));
        Assert.Equal(["continue_watching", "recently_added"], kept!.Rows!.Select(r => r.Kind.ToString()!.ToLowerInvariant()));
    }

    [Fact]
    public async Task AWatchChangeToSomethingNotShownIsReadOnceAMinuteAfterTheLastAsk()
    {
        var clock = new ManualTime(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Lantern);
        var signedIn = SignIn(server, clock, 10, 99);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();

        await Write(signedIn, _ => { }, Watch(99));
        clock.Advance(TimeSpan.FromSeconds(30));
        await Write(signedIn, _ => { }, Watch(99));
        clock.Advance(TimeSpan.FromSeconds(29));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Single(Reads(server));

        clock.Advance(TimeSpan.FromSeconds(2));
        await B.Until(() => Reads(server).Count == 2);
        Assert.Contains("rows=continue_watching", Reads(server)[1].Query);
        home.Dispose();
    }

    [Fact]
    public async Task WatchChangesHeardWhileHiddenAskNothingAndReadTheWatchingRowsOnceOnShowing()
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Lantern);
        var signedIn = SignIn(server, null, 10, 99);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();
        home.Disappear();

        await Write(signedIn, _ => { }, Watch(10));
        await Write(signedIn, _ => { }, Watch(99));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Single(Reads(server));

        await home.AppearAsync();
        await B.Until(() => Reads(server).Count == 2);
        Assert.Contains("rows=continue_watching", Reads(server)[1].Query);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(2, Reads(server).Count);
    }

    [Fact]
    public async Task ALibraryBurstReadsHomeWholeOnceASecondAfterItsLastCommit()
    {
        var clock = new ManualTime(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Lantern);
        var signedIn = SignIn(server, clock, 10);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();

        await Write(signedIn, _ => { }, ("item", [B.Id(10)]));
        clock.Advance(TimeSpan.FromMilliseconds(600));
        await Write(signedIn, _ => { }, ("home_row", [Admin, "on_now"]));
        clock.Advance(TimeSpan.FromMilliseconds(600));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Single(Reads(server));

        clock.Advance(TimeSpan.FromMilliseconds(500));
        await B.Until(() => Reads(server).Count == 2);
        Assert.DoesNotContain("rows=", Reads(server)[1].Query);
        home.Dispose();
    }

    [Fact]
    public async Task AStationsCommitReadsHomeWholeAndFavoritesAndPlaylistsReadNothing()
    {
        var clock = new ManualTime(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Lantern);
        var signedIn = SignIn(server, clock, 10);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();

        await Write(signedIn, _ => { }, ("favorite", [Admin, B.Id(10)]));
        await Write(signedIn, _ => { }, ("playlist", [B.Id(10)]));
        clock.Advance(TimeSpan.FromSeconds(5));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Single(Reads(server));

        await Write(signedIn, _ => { }, ("station", [B.Id(10)]));
        clock.Advance(TimeSpan.FromSeconds(2));
        await B.Until(() => Reads(server).Count == 2);
        Assert.DoesNotContain("rows=", Reads(server)[1].Query);
        home.Dispose();
    }

    [Fact]
    public async Task AProgressChangeToAShownPlaylistReadsTheWatchingRowsAtOnce()
    {
        var entry = Entry(B.Movie(10, "Part One"), B.State(10, positionMs: 600_000),
            $$""" "playlist":{"id":"{{B.Id(700)}}","name":"Marathon"},"playlistProgress":{"status":"resuming","index":0,"count":3}""");
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Home(Row("continue_watching", entry)));
        var signedIn = SignIn(server, null, 10);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();

        await Write(signedIn, _ => { }, ("playlist_progress", [Admin, B.Id(700)]));

        await B.Until(() => Reads(server).Count == 2);
        Assert.Contains("rows=continue_watching", Reads(server)[1].Query);
    }

    [Fact]
    public async Task ALibraryChangeWhileHiddenWaitsForHomeToBeShownAgain()
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Home(Row("recently_added", Entry(B.Movie(40, "Fresh")))));
        var signedIn = SignIn(server, null, 40);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();
        home.Disappear();
        var reads = server.Requests.Count;

        await Write(signedIn, _ => { }, ("item", [B.Id(40)]));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(reads, server.Requests.Count);
        await home.AppearAsync();
        Assert.Equal(reads + 1, server.Requests.Count);
    }

    [Fact]
    public async Task ReturningToTheForegroundReadsHomeWhole()
    {
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Lantern);
        var signedIn = SignIn(server, null, 10);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();

        try
        {
            signedIn.Sync.Start();
            await B.Until(() => Reads(server).Count == 2);
            Assert.DoesNotContain("rows=", Reads(server)[1].Query);
        }
        finally
        {
            signedIn.Sync.Stop();
        }
    }

    [Fact]
    public async Task OnNowIsReadAloneWhenAProgramOfAStationItShowsStartsOrEnds()
    {
        var clock = new ManualTime(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow();
        string Station(DateTimeOffset ends) =>
            $$$"""{"station":{"id":"{{{B.Id(800)}}}","name":"Movies","kind":"movies","onAir":{"status":"on_air","now":{"startsAt":"{{{now.AddMinutes(-30):O}}}","endsAt":"{{{ends:O}}}"}""" + "}}}";
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Home(Row("on_now", Station(now.AddMinutes(10)))));
        var signedIn = SignIn(server, clock);
        var home = new HomeViewModel(signedIn, new HomeRoute());
        await home.AppearAsync();
        Assert.Single(Reads(server));

        server.Json("GET", "/profiles/{id}/home", Home(Row("on_now", Station(now.AddMinutes(40)))));
        clock.Advance(TimeSpan.FromMinutes(9));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Single(Reads(server));

        clock.Advance(TimeSpan.FromMinutes(2));
        await B.Until(() => Reads(server).Count == 2);
        Assert.Contains("rows=on_now", Reads(server)[1].Query);
        home.Dispose();
    }

    [Fact]
    public void AWatchRowsAnswerReplacesTheKeptKindsInPlaceAddsThemWhereTheirKindGoesAndDropsThoseItLacks()
    {
        HomeRow Row(HomeRowKind kind, string title) => new() { Kind = kind, Entries = [new HomeEntry { Item = new Item { Id = Guid.NewGuid(), ParsedTitle = title } }] };
        var kept = new Home { Rows = [Row(HomeRowKind.Continue_watching, "old"), Row(HomeRowKind.Next_up, "old next"), Row(HomeRowKind.Recently_added, "recent")] };

        var patched = HomeAnswer.Patched(kept, [Row(HomeRowKind.Continue_watching, "new"), Row(HomeRowKind.On_now, "now")], [HomeRowKind.Continue_watching, HomeRowKind.Next_up, HomeRowKind.On_now]);

        Assert.Equal([("Continue_watching", "new"), ("On_now", "now"), ("Recently_added", "recent")],
            patched.Rows!.Select(r => (r.Kind.ToString()!, r.Entries![0].Item!.ParsedTitle!)));
    }

    [Theory]
    [MemberData(nameof(ContractReadTests.Sets), MemberType = typeof(ContractReadTests))]
    public async Task RecordedHomeReads(string set)
    {
        using var recorded = JsonDocument.Parse(Contract.Read(set, "getMe.json"));
        var profile = recorded.RootElement.GetProperty("activeProfileId").GetGuid();
        var me = new Me { ActiveProfileId = profile, Profiles = [new Account { Id = profile, Name = "Me", Kind = AccountKind.Adult }] };
        var home = new HomeViewModel(Contract.Server(set).SignIn(me, set: set), new HomeRoute());
        await home.AppearAsync();
        Assert.Null(home.Error);
        Assert.False(home.IsEmpty);
    }

    private static (FakeServer, HomeViewModel, ManualTime) AtEleven()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 31, 23, 0, 0, TimeSpan.Zero));
        var server = new FakeServer().Json("GET", "/profiles/{id}/home", Home());
        return (server, new HomeViewModel(server.SignIn(B.Me(), time: time), new HomeRoute()), time);
    }

    [Fact]
    public async Task AShownHomeReadsAgainOnceWhenTheLocalDayTurnsOver()
    {
        var (server, home, time) = AtEleven();
        await home.AppearAsync();
        time.Advance(TimeSpan.FromMinutes(59));
        Assert.Single(server.Sent("GET", "/profiles/{id}/home"));

        time.Advance(TimeSpan.FromMinutes(2));
        await B.Until(() => server.Sent("GET", "/profiles/{id}/home").Count == 2);
        Assert.Equal("2026-12-31", B.Query(server.Sent("GET", "/profiles/{id}/home")[0], "date"));
        Assert.Equal("2027-01-01", B.Query(server.Sent("GET", "/profiles/{id}/home")[1], "date"));

        time.Advance(TimeSpan.FromHours(24));
        await B.Until(() => server.Sent("GET", "/profiles/{id}/home").Count == 3);
        home.Dispose();
    }

    [Fact]
    public async Task AHiddenHomeWaitsForNothingAndReadsWhenShownOnANewDay()
    {
        var (server, home, time) = AtEleven();
        await home.AppearAsync();
        home.Disappear();
        time.Advance(TimeSpan.FromHours(3));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Single(server.Sent("GET", "/profiles/{id}/home"));

        await home.AppearAsync();
        Assert.Equal(2, server.Sent("GET", "/profiles/{id}/home").Count);
        Assert.Equal("2027-01-01", B.Query(server.Sent("GET", "/profiles/{id}/home")[1], "date"));
        home.Dispose();
    }

    [Fact]
    public async Task AHomeShownAgainOnTheSameDayReadsNothing()
    {
        var (server, home, time) = AtEleven();
        await home.AppearAsync();
        home.Disappear();
        time.Advance(TimeSpan.FromMinutes(30));
        await home.AppearAsync();
        Assert.Single(server.Sent("GET", "/profiles/{id}/home"));
        home.Dispose();
    }
}
