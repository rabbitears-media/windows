using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;

namespace RabbitEars.Core.Tests.Browse;

public class ItemViewModelTests
{
    private static readonly Guid Theatrical = B.Id(701);
    private static readonly Guid Directors = B.Id(702);

    private const string Editions = """
        "editions":[{"id":"01a2c383-0000-7000-8000-000000000701","name":"Theatrical","isDefault":true,"runtimeMs":6000000,"copies":[{"quality":"1080p","height":1080,"width":1920}]},
        {"id":"01a2c383-0000-7000-8000-000000000702","name":"Director’s Cut","runtimeMs":7200000}]
        """;

    private static FakeServer Server(int id, string item, string? state = null)
    {
        var server = new FakeServer().Json("GET", $"/items/{B.Id(id)}", item);
        if (state is not null) server.Json("GET", $"/profiles/{{id}}/watch-state/{B.Id(id)}", state);
        return server;
    }

    private static (ItemViewModel Vm, List<Route> Routes, RabbitEars.Core.Session.SignedIn SignedIn) Open(FakeServer server, int id, AccountKind kind = AccountKind.Adult, string[]? features = null)
    {
        var signedIn = B.SignIn(server, features, kind);
        return (new ItemViewModel(signedIn, new ItemRoute(B.Id(id))), B.Navigated(signedIn), signedIn);
    }

    /// <summary>A server listing the given children under each parent id.</summary>
    private static FakeServer WithChildren(FakeServer server, Dictionary<int, string[]> children) =>
        server.Json("GET", "/profiles/{id}/watch-state", B.Page([])).On("GET", "/items", sent =>
        {
            var parent = Guid.Parse(B.Query(sent, "parentId"));
            var key = children.Keys.First(k => B.Id(k) == parent);
            return FakeServer.Answer(200, B.Page(children[key]));
        });

    // Movies.

    [Fact]
    public async Task AMovieSaysWhatItIsAndOffersItsEditions()
    {
        var server = Server(10, B.Movie(10, "Lantern", 2001, 100, Editions));
        var (vm, _, _) = Open(server, 10);
        await vm.AppearAsync();

        Assert.Equal(DetailKind.Movie, vm.Kind);
        Assert.Equal("Lantern", vm.Title);
        Assert.Equal("1h 40m · 2001", vm.Line);
        Assert.Equal(["Theatrical", "Director’s Cut"], vm.Editions.Select(e => e.Name));
        Assert.Equal("1h 40m · 1080p", vm.Editions[0].Line);
        Assert.Equal(Theatrical, vm.SelectedEdition!.Id);
        Assert.True(vm.HasEditions);
        Assert.Equal("Play", vm.PlayLabel);
        Assert.True(vm.CanPlay);
        Assert.Equal(B.Id(10), vm.ItemId);
    }

    [Fact]
    public async Task ResumeIsOfferedOnlyForTheEditionTheSavedPlaceBelongsTo()
    {
        var server = Server(10, B.Movie(10, "Lantern", 2001, 100, Editions), B.State(10, positionMs: 600_000, edition: 702));
        var (vm, routes, _) = Open(server, 10);
        await vm.AppearAsync();

        Assert.Equal(Directors, vm.SelectedEdition!.Id);
        Assert.Equal("Resume", vm.PlayLabel);
        Assert.Equal("1h 30m left", vm.PlayLine);
        Assert.True(vm.CanStartOver);
        vm.PlayCommand.Execute(null);
        var resume = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal((B.Id(10), (Guid?)Directors, (long?)null), (resume.ItemId, resume.EditionId, resume.PositionMs));

        vm.StartOverCommand.Execute(null);
        Assert.Equal(0, Assert.IsType<PlayerRoute>(routes[^1]).Request.PositionMs);

        vm.SelectedEdition = vm.Editions[0];
        Assert.Equal("Play", vm.PlayLabel);
        Assert.False(vm.CanStartOver);
        vm.PlayCommand.Execute(null);
        var other = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal((Theatrical, 0L), (other.EditionId, other.PositionMs));
    }

    [Fact]
    public async Task AWatchTogetherCarriesTheAudioPickOnlyWhileTheDefaultEditionIsChosen()
    {
        const string cuts = """
            "editions":[{"id":"01a2c383-0000-7000-8000-000000000701","name":"Theatrical","isDefault":true,"copies":[{"mediaFileId":"01a2c383-0000-7000-8000-000000000801"}]},
            {"id":"01a2c383-0000-7000-8000-000000000702","name":"Director’s Cut","isDefault":false,"copies":[{"mediaFileId":"01a2c383-0000-7000-8000-000000000802"}]}]
            """;
        const string files = """
            {"items":[
             {"id":"01a2c383-0000-7000-8000-000000000801","tracks":[
               {"id":"01a2c383-0000-7000-8000-000000000811","kind":"audio","streamIndex":1,"language":"eng","channels":6,"isDefault":true},
               {"id":"01a2c383-0000-7000-8000-000000000812","kind":"audio","streamIndex":2,"language":"fra","channels":2}]},
             {"id":"01a2c383-0000-7000-8000-000000000802","tracks":[
               {"id":"01a2c383-0000-7000-8000-000000000815","kind":"audio","streamIndex":1,"language":"eng","channels":6,"isDefault":true},
               {"id":"01a2c383-0000-7000-8000-000000000816","kind":"audio","streamIndex":2,"language":"spa","channels":2}]}]}
            """;
        var server = Server(10, B.Movie(10, "Lantern", 2001, 100, cuts)).Json("GET", "/media-files", files);
        var (vm, routes, _) = Open(server, 10);
        await vm.AppearAsync();
        Assert.Null(vm.TogetherAudioTrackId);

        vm.SelectedAudio = vm.AudioTracks[1];
        Assert.Equal(B.Id(812), vm.TogetherAudioTrackId);

        vm.SelectedEdition = vm.Editions[1];
        vm.SelectedAudio = vm.AudioTracks[1];
        vm.PlayCommand.Execute(null);
        Assert.Equal(B.Id(816), Assert.IsType<PlayerRoute>(routes[^1]).Request.AudioTrackId);
        Assert.Null(vm.TogetherAudioTrackId);
    }

    [Fact]
    public async Task AudioOffersTheTracksOfTheChosenEditionsFileAndPlaySendsOnlyAPick()
    {
        const string cuts = """
            "editions":[{"id":"01a2c383-0000-7000-8000-000000000701","name":"Theatrical","isDefault":true,"copies":[{"mediaFileId":"01a2c383-0000-7000-8000-000000000801"}]},
            {"id":"01a2c383-0000-7000-8000-000000000702","name":"Director’s Cut","copies":[{"mediaFileId":"01a2c383-0000-7000-8000-000000000802"}]}]
            """;
        const string files = """
            {"items":[
             {"id":"01a2c383-0000-7000-8000-000000000802","tracks":[{"id":"01a2c383-0000-7000-8000-000000000813","kind":"audio","streamIndex":1,"language":"eng","channels":2}]},
             {"id":"01a2c383-0000-7000-8000-000000000801","tracks":[
               {"id":"01a2c383-0000-7000-8000-000000000810","kind":"video","streamIndex":0},
               {"id":"01a2c383-0000-7000-8000-000000000812","kind":"audio","streamIndex":2,"language":"fra","channels":2},
               {"id":"01a2c383-0000-7000-8000-000000000811","kind":"audio","streamIndex":1,"language":"eng","channels":6,"isDefault":true},
               {"id":"01a2c383-0000-7000-8000-000000000814","kind":"subtitle","streamIndex":3,"language":"eng"}]}]}
            """;
        var server = Server(10, B.Movie(10, "Lantern", 2001, 100, cuts)).Json("GET", "/media-files", files);
        var (vm, routes, _) = Open(server, 10);
        await vm.AppearAsync();

        Assert.Contains("itemId=" + B.Id(10), server.Sent("GET", "/media-files")[0].Query);
        Assert.True(vm.HasAudioChoices);
        Assert.Equal(["English · 5.1", "French · Stereo"], vm.AudioTracks.Select(a => a.Label));
        Assert.Equal(B.Id(811), vm.SelectedAudio!.Id);
        vm.PlayCommand.Execute(null);
        Assert.Null(Assert.IsType<PlayerRoute>(routes[^1]).Request.AudioTrackId);

        vm.SelectedAudio = vm.AudioTracks[1];
        vm.PlayCommand.Execute(null);
        Assert.Equal(B.Id(812), Assert.IsType<PlayerRoute>(routes[^1]).Request.AudioTrackId);

        // A pick names a track of one edition's file: another edition drops it.
        vm.SelectedEdition = vm.Editions[1];
        Assert.False(vm.HasAudioChoices);
        Assert.Empty(vm.AudioTracks);
        vm.PlayCommand.Execute(null);
        var cut = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal((Directors, (Guid?)null), (cut.EditionId, cut.AudioTrackId));
        vm.SelectedEdition = vm.Editions[0];
        Assert.Equal(B.Id(811), vm.SelectedAudio!.Id);
        vm.PlayCommand.Execute(null);
        Assert.Null(Assert.IsType<PlayerRoute>(routes[^1]).Request.AudioTrackId);
    }

    [Fact]
    public async Task AFileListThatCannotBeReadOffersNoAudio()
    {
        var server = Server(10, B.Movie(10, "Lantern")).On("GET", "/media-files", _ => FakeServer.Refusal(500, "internal"));
        var (vm, _, _) = Open(server, 10);
        await vm.AppearAsync();
        Assert.Null(vm.Error);
        Assert.Equal("Lantern", vm.Title);
        Assert.False(vm.HasAudioChoices);
    }

    [Fact]
    public async Task AMovieWithNoFileCannotPlay()
    {
        var (vm, _, _) = Open(Server(10, B.Movie(10, "Gone", extra: """ "unavailable":true """)), 10);
        await vm.AppearAsync();
        Assert.False(vm.CanPlay);
    }

    [Fact]
    public async Task AMissingItemShowsTheError()
    {
        var (vm, _, _) = Open(new FakeServer(), 10);
        await vm.AppearAsync();
        Assert.NotNull(vm.Error);
    }

    [Fact]
    public async Task MarkWatchedWritesTheStateAndTheLabelFollowsTheServer()
    {
        var watched = false;
        var server = Server(10, B.Movie(10, "Lantern"));
        server.On("GET", $"/profiles/{{id}}/watch-state/{B.Id(10)}", _ => FakeServer.Answer(200, B.State(10, watched: watched)));
        server.On("PUT", $"/profiles/{{id}}/watch-state/{B.Id(10)}", _ =>
        {
            watched = true;
            return FakeServer.Answer(200, B.State(10, watched: true));
        });
        var (vm, _, _) = Open(server, 10);
        await vm.AppearAsync();
        Assert.Equal("Mark as Watched", vm.WatchedLabel);

        await vm.ToggleWatchedCommand.ExecuteAsync(null);

        var body = server.Sent("PUT", $"/profiles/{B.Profile}/watch-state/{B.Id(10)}").Single().Json;
        Assert.True(body.GetProperty("watched").GetBoolean());
        Assert.Equal(0, body.GetProperty("positionMs").GetInt64());
        Assert.Equal("Mark as Unwatched", vm.WatchedLabel);
    }

    [Fact]
    public async Task FavoritingWritesAndUnfavoritingDeletes()
    {
        var server = Server(10, B.Movie(10, "Lantern"))
            .Json("PUT", $"/profiles/{{id}}/favorites/{B.Id(10)}", "", 204)
            .Json("DELETE", $"/profiles/{{id}}/favorites/{B.Id(10)}", "", 204);
        var (vm, _, _) = Open(server, 10);
        await vm.AppearAsync();
        Assert.Equal("Favorite", vm.FavoriteLabel);

        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.True(vm.IsFavorite);
        Assert.Equal("Unfavorite", vm.FavoriteLabel);
        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.False(vm.IsFavorite);
        Assert.Single(server.Sent("PUT", $"/profiles/{B.Profile}/favorites/{B.Id(10)}"));
        Assert.Single(server.Sent("DELETE", $"/profiles/{B.Profile}/favorites/{B.Id(10)}"));
    }

    [Fact]
    public async Task AFavoriteThatFailsKeepsItsStateAndSaysWhy()
    {
        var server = Server(10, B.Movie(10, "Lantern")).On("PUT", $"/profiles/{{id}}/favorites/{B.Id(10)}", _ => FakeServer.Refusal(500, "internal", "Nope."));
        var (vm, _, _) = Open(server, 10);
        await vm.AppearAsync();
        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.False(vm.IsFavorite);
        Assert.Equal("Nope.", vm.Notice);
    }

    [Fact]
    public async Task DismissIsOfferedInProgressAndForgetsThePlace()
    {
        var server = Server(10, B.Movie(10, "Lantern"), B.State(10, positionMs: 600_000))
            .Json("DELETE", $"/profiles/{{id}}/watch-state/{B.Id(10)}/position", "", 204);
        var (vm, _, _) = Open(server, 10);
        await vm.AppearAsync();
        Assert.True(vm.CanDismiss);
        await vm.DismissCommand.ExecuteAsync(null);
        Assert.Single(server.Sent("DELETE", $"/profiles/{B.Profile}/watch-state/{B.Id(10)}/position"));
    }

    [Fact]
    public async Task ForSetsOrClearsTheMarkForAnAdultOnAMovieOrShowOnly()
    {
        var server = Server(10, B.Movie(10, "Lantern"))
            .Json("PUT", $"/items/{B.Id(10)}/audience", "", 204)
            .Json("DELETE", $"/items/{B.Id(10)}/audience", "", 204);
        var (vm, _, _) = Open(server, 10);
        await vm.AppearAsync();
        Assert.True(vm.CanSetFor);
        Assert.Equal("Adults", vm.ForName);
        Assert.Equal(["By rating", "Adults", "Everyone", "Kids"], vm.ForOptions.Select(o => o.Name));

        await vm.SetForCommand.ExecuteAsync(vm.ForOptions[3]);
        Assert.Equal("kids", server.Sent("PUT", $"/items/{B.Id(10)}/audience").Single().Json.GetProperty("audience").GetString());
        await vm.SetForCommand.ExecuteAsync(vm.ForOptions[0]);
        Assert.Single(server.Sent("DELETE", $"/items/{B.Id(10)}/audience"));

        var (kid, _, _) = Open(server, 10, AccountKind.Kid);
        await kid.AppearAsync();
        Assert.False(kid.CanSetFor);
    }

    [Fact]
    public async Task CastAndCrewShowOncePerPersonWithAllTheirJobs()
    {
        var person = (int n) => B.Id(n);
        var server = Server(10, B.Movie(10, "Lantern")).Json("GET", $"/items/{B.Id(10)}/credits", $$"""
            {"cast":[{"personId":"{{person(81)}}","name":"Ada","character":"Ray"},{"personId":"{{person(82)}}","name":"Bo","character":"Sam"}],
             "crew":[{"personId":"{{person(83)}}","name":"Cy","job":"Director"},{"personId":"{{person(83)}}","name":"Cy","job":"Writer"},{"personId":"{{person(84)}}","name":"Di","job":"Writer"}]}
            """);
        var (vm, routes, _) = Open(server, 10);
        await vm.AppearAsync();

        Assert.Equal([("Ada", "Ray"), ("Bo", "Sam")], vm.Cast.Select(c => (c.Title, c.Subtitle!)));
        Assert.Equal([("Cy", "Director, Writer"), ("Di", "Writer")], vm.Crew.Select(c => (c.Title, c.Subtitle!)));
        Assert.Equal(new PersonRoute(B.Id(83)), vm.Crew[0].Route);
        Assert.Equal(CardShape.Circle, vm.Cast[0].Shape);
        Assert.Empty(routes);
    }

    [Fact]
    public async Task RelatedCollectionsAndNeighborsAreListedWithoutTheTitleItself()
    {
        var server = Server(10, B.Movie(10, "Part Two")).Json("GET", $"/items/{B.Id(10)}/related", $$"""
            {"collections":[{"collection":{"id":"{{B.Id(600)}}","name":"Saga"},"items":[{{B.Movie(9, "Part One")}},{{B.Movie(10, "Part Two")}},{{B.Movie(11, "Part Three")}}]}],
             "previous":{{B.Movie(9, "Part One")}},"next":{{B.Movie(11, "Part Three")}}}
            """);
        var (vm, _, _) = Open(server, 10);
        await vm.AppearAsync();

        var shelf = Assert.Single(vm.RelatedShelves);
        Assert.Equal(["Part One", "Part Three"], shelf.Cards.Select(c => c.Title));
        Assert.Equal(new CollectionRoute(B.Id(600)), shelf.SeeAll);
        Assert.Equal("See all Saga", shelf.SeeAllLabel);
        Assert.Equal(("Part One", "Part Three"), (vm.Previous!.Title, vm.Next!.Title));
        Assert.Equal("Previous film", vm.PreviousLabel);
    }

    [Fact]
    public async Task OccasionsInSeasonListTheirOtherMembersWithSeeAll()
    {
        var server = Server(10, B.Movie(10, "Pumpkin"))
            .Json("GET", "/profiles/{id}/occasions", $$"""{"items":[{"id":"{{B.Id(500)}}","name":"Halloween","headline":"Spooky season"}]}""")
            .Json("GET", "/profiles/{id}/watch-state", B.Page([]))
            .Json("GET", "/items", B.Page([B.Movie(10, "Pumpkin"), B.Movie(12, "Ghost")]));
        var (vm, _, _) = Open(server, 10);
        await vm.AppearAsync();

        var shelf = Assert.Single(vm.OccasionShelves);
        Assert.Equal("Spooky season", shelf.Title);
        Assert.Equal(["Ghost"], shelf.Cards.Select(c => c.Title));
        Assert.Equal(new OccasionRoute(B.Id(500)), shelf.SeeAll);
        var asked = server.Requests.First(r => r.Path == "/profiles/" + B.Profile + "/occasions");
        Assert.Equal(B.Id(10).ToString(), B.Query(asked, "itemId"));
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", B.Query(asked, "date"));
    }

    // Shows and seasons.

    [Fact]
    public async Task AShowPlaysTheServersNextEpisodeAndListsItsSeasonsWithTheirSteps()
    {
        var server = Server(20, B.Show(20, "Alpha"))
            .Json("GET", $"/profiles/{{id}}/show-progress/{B.Id(20)}", $$"""
                {"showId":"{{B.Id(20)}}","seasons":2,"episodes":4,"unwatched":3,"inProgress":false,"watchStep":25,"nextEpisodeId":"{{B.Id(31)}}",
                 "seasonProgress":[{"seasonId":"{{B.Id(21)}}","episodes":2,"unwatched":1,"inProgress":false,"watchStep":50},{"seasonId":"{{B.Id(22)}}","episodes":2,"unwatched":2,"inProgress":false,"watchStep":0}]}
                """)
            .Json("GET", $"/items/{B.Id(31)}", B.Episode(31, 21, 20, 2, "Second"))
            .Json("GET", $"/profiles/{{id}}/watch-state/{B.Id(31)}", B.State(31, positionMs: 600_000));
        WithChildren(server, new() { [20] = [B.Season(21, 20, 1), B.Season(22, 20, 2)] });
        var (vm, routes, _) = Open(server, 20);
        await vm.AppearAsync();

        Assert.Equal(DetailKind.Show, vm.Kind);
        Assert.Equal("45m · 2 seasons", vm.Line);
        Assert.Equal(25, vm.WatchStep);
        Assert.Equal([("Season 1", 50), ("Season 2", 0)], vm.Seasons.Select(s => (s.Title, s.WatchStep)));
        Assert.Equal(B.Id(31), vm.NextUp!.Id);
        Assert.Equal("Resume", vm.PlayLabel);
        Assert.StartsWith("S1 E2 · Second · ", vm.PlayLine);
        vm.PlayCommand.Execute(null);
        Assert.Equal(B.Id(31), Assert.IsType<PlayerRoute>(routes[^1]).Request.ItemId);
        Assert.True(vm.CanShuffle);
        Assert.False(vm.CanDismiss);
    }

    [Fact]
    public async Task MarkingAShowWatchedUsesTheBatchWrite()
    {
        var server = Server(20, B.Show(20, "Alpha")).Json("PUT", "/profiles/{id}/watch-state/batch", "", 204);
        WithChildren(server, new() { [20] = [] });
        var (vm, _, _) = Open(server, 20);
        await vm.AppearAsync();
        await vm.ToggleWatchedCommand.ExecuteAsync(null);
        var body = server.Sent("PUT", $"/profiles/{B.Profile}/watch-state/batch").Single().Json;
        Assert.Equal(B.Id(20).ToString(), body.GetProperty("itemIds")[0].GetString());
        Assert.True(body.GetProperty("watched").GetBoolean());
    }

    private static readonly string[] Played = ["2026-01-01T00:00:00Z", "2026-02-01T00:00:00Z"];

    [Theory]
    [InlineData("", 41)]
    [InlineData("a", 42)]
    [InlineData("ab", 43)]
    [InlineData("abc", 41)]
    [InlineData("ac", 42)]
    public async Task ASeasonPlaysTheEpisodeInProgressElseTheOneAfterTheLastWatchedElseTheFirstUnwatched(string watched, int expected)
    {
        // Season 21: episodes 41..43. "a" watched first; "ab" watched in order; "abc" all.
        var states = new List<string>();
        if (watched.Contains('a')) states.Add(B.State(41, watched: true, lastPlayed: Played[0]));
        if (watched.Contains('b')) states.Add(B.State(42, watched: true, lastPlayed: Played[1]));
        if (watched.Contains('c')) states.Add(B.State(43, watched: true, lastPlayed: "2026-03-01T00:00:00Z"));
        var server = Server(21, B.Season(21, 20, 1)).Json("GET", $"/items/{B.Id(20)}", B.Show(20, "Alpha"));
        WithChildren(server, new() { [21] = [B.Episode(41, 21, 20, 1, "One"), B.Episode(42, 21, 20, 2, "Two"), B.Episode(43, 21, 20, 3, "Three")] });
        server.Json("GET", "/profiles/{id}/watch-state", B.Page(states));
        var (vm, _, _) = Open(server, 21);
        await vm.AppearAsync();

        Assert.Equal(DetailKind.Season, vm.Kind);
        Assert.Equal(B.Id(expected), vm.NextUp!.Id);
    }

    [Fact]
    public async Task ASeasonResumesTheEpisodeInProgressBeforeAnyOther()
    {
        var server = Server(21, B.Season(21, 20, 1)).Json("GET", $"/items/{B.Id(20)}", B.Show(20, "Alpha"));
        WithChildren(server, new() { [21] = [B.Episode(41, 21, 20, 1, "One"), B.Episode(42, 21, 20, 2, "Two"), B.Episode(43, 21, 20, 3, "Three")] });
        server.Json("GET", "/profiles/{id}/watch-state", B.Page([B.State(41, watched: true, lastPlayed: Played[1]), B.State(43, positionMs: 600_000, lastPlayed: Played[0])]));
        server.Json("GET", $"/profiles/{{id}}/watch-state/{B.Id(43)}", B.State(43, positionMs: 600_000));
        var (vm, _, _) = Open(server, 21);
        await vm.AppearAsync();
        Assert.Equal(B.Id(43), vm.NextUp!.Id);
        Assert.Equal("Resume", vm.PlayLabel);
        Assert.Equal(["One", "Two", "Three"], vm.Episodes.Select(e => e.Title));
        Assert.Equal("Season 1", vm.Title);
        Assert.Equal("Alpha", vm.Eyebrow);
    }

    [Fact]
    public async Task ShuffleQueuesEveryEpisodeWithAFileOnceAndStartsEachFromTheTop()
    {
        var server = Server(21, B.Season(21, 20, 1)).Json("GET", $"/items/{B.Id(20)}", B.Show(20, "Alpha"));
        WithChildren(server, new()
        {
            [21] = [B.Episode(41, 21, 20, 1, "One"), B.Episode(42, 21, 20, 2, "Two", """ "unavailable":true """), B.Episode(43, 21, 20, 3, "Three"), B.Episode(44, 21, 20, 4, "Four")],
        });
        var (vm, routes, _) = Open(server, 21);
        await vm.AppearAsync();
        Assert.True(vm.CanShuffle);

        await vm.ShuffleCommand.ExecuteAsync(null);

        var request = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal(0, request.PositionMs);
        Assert.Equal([B.Id(41), B.Id(43), B.Id(44)], request.Queue!.Append(request.ItemId).Order());
        Assert.Equal(2, request.Queue!.Count);
    }

    [Fact]
    public async Task ShufflingAShowReadsEverySeasonsEpisodes()
    {
        var server = Server(20, B.Show(20, "Alpha"));
        WithChildren(server, new()
        {
            [20] = [B.Season(21, 20, 1), B.Season(22, 20, 2)],
            [21] = [B.Episode(41, 21, 20, 1, "One")],
            [22] = [B.Episode(51, 22, 20, 1, "Two"), B.Episode(52, 22, 20, 2, "Three")],
        });
        var (vm, routes, _) = Open(server, 20);
        await vm.AppearAsync();
        await vm.ShuffleCommand.ExecuteAsync(null);
        var request = Assert.IsType<PlayerRoute>(routes[^1]).Request;
        Assert.Equal([B.Id(41), B.Id(51), B.Id(52)], request.Queue!.Append(request.ItemId).Order());
    }

    [Fact]
    public async Task AnEpisodeNamesItsShowAndLinksToItAndItsSeason()
    {
        var server = Server(41, B.Episode(41, 21, 20, 5, "Pilot")).Json("GET", $"/items/{B.Id(20)}", B.Show(20, "Alpha"));
        var (vm, routes, _) = Open(server, 41);
        await vm.AppearAsync();

        Assert.Equal(DetailKind.Episode, vm.Kind);
        Assert.Equal("Pilot", vm.Title);
        Assert.Equal("Alpha · S1 E5", vm.Eyebrow);
        Assert.Equal("Next episode", vm.NextLabel);
        Assert.False(vm.CanSetFor);
        vm.GoToShowCommand.Execute(null);
        vm.GoToSeasonCommand.Execute(null);
        Assert.Equal<Route>([new ItemRoute(B.Id(20)), new ItemRoute(B.Id(21))], routes);
    }

    [Fact]
    public async Task AWatchChangeToThisItemReloadsItExceptTheEchoOfItsOwnWrite()
    {
        var server = Server(10, B.Movie(10, "Lantern")).Json("PUT", $"/profiles/{{id}}/watch-state/{B.Id(10)}", B.State(10, watched: true));
        var (vm, _, signedIn) = Open(server, 10);
        await vm.AppearAsync();
        int Reads() => server.Sent("GET", $"/items/{B.Id(10)}").Count;
        Assert.Equal(1, Reads());

        signedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = B.Id(10) });
        await B.Until(() => Reads() == 2);

        await vm.ToggleWatchedCommand.ExecuteAsync(null);
        Assert.Equal(3, Reads());
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = B.Id(10) });
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = B.Id(99) });
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(3, Reads());
    }

    [Theory]
    [InlineData("0.60.0", "getItem-movie.json")]
    [InlineData("current", "getItem-movie.json")]
    [InlineData("future", "getItem-movie.json")]
    [InlineData("0.60.0", "getItem-show.json")]
    [InlineData("current", "getItem-show.json")]
    [InlineData("future", "getItem-show.json")]
    public async Task RecordedItemsRead(string set, string file)
    {
        var id = JsonDocument.Parse(Contract.Read(set, file)).RootElement.GetProperty("id").GetGuid();
        var vm = new ItemViewModel(B.SignIn(Contract.Server(set)), new ItemRoute(id));
        await vm.AppearAsync();
        Assert.Null(vm.Error);
        Assert.NotEqual("", vm.Title);
    }
}
