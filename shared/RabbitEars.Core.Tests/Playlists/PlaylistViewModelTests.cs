using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Playlists;

public class PlaylistViewModelTests
{
    private static readonly string[] Three = [Entry(1, "Alien"), Entry(2, "Brazil"), Entry(3, "Casino")];
    private static readonly string[] ThreeRows = [Row(1, 1, "Alien"), Row(2, 2, "Brazil"), Row(3, 3, "Casino")];

    private static (PlaylistViewModel Vm, FakeServer Server, Trail Trail, RabbitEars.Core.Session.SignedIn SignedIn) Open(
        string? playlist = null, string[]? entries = null, string[]? order = null, string? progress = null, Me? me = null, string[]? features = null)
    {
        var server = new FakeServer().Json("GET", $"{Base}/{{id}}", playlist ?? Playlist(7, "Weekend"))
            .Paged($"{Base}/{{id}}/entries", entries ?? Three)
            .Paged($"{Base}/{{id}}/play-order", order ?? ThreeRows);
        if (progress is not null) server.Json("GET", $"{Base}/{{id}}/progress", progress);
        var signedIn = server.SignIn(me ?? Adult(), features);
        return (new PlaylistViewModel(signedIn, new PlaylistRoute(P(7))), server, new Trail(signedIn), signedIn);
    }

    private static PlayRequest Played(Trail trail) => Assert.IsType<PlayerRoute>(Assert.Single(trail.Routes)).Request;

    [Fact]
    public async Task ShowsTheHeaderAndEntriesAsRowsAndPlaysFromTheTop()
    {
        var (vm, _, trail, _) = Open();
        await vm.AppearAsync();
        Assert.Equal(("Weekend", "3 movies · 6h 10m", "Play", "1 of 3 · Alien"), (vm.Name, vm.Summary, vm.PlayLabel, vm.PlaySpan));
        Assert.Equal(["1", "2", "3"], vm.Entries.Select(r => r.Number));
        var first = vm.Entries[0];
        Assert.Equal(("Alien", "1h 40m", "/api/v2/artwork/poster/1"), (first.Title, first.Detail, first.Artwork));
        Assert.Equal(new ItemRoute(P(1)), first.Route);
        Assert.False(vm.HasProgress);
        Assert.Equal(P(1), vm.PlayItemId);

        await vm.PlayCommand.ExecuteAsync(null);
        var play = Played(trail);
        Assert.Equal((P(1), P(901), P(7), 0, null), (play.ItemId, play.EditionId, play.PlaylistId, play.Index, play.PositionMs));
    }

    [Theory]
    [InlineData("owner", false, true, true, true, false)]
    [InlineData("write", false, true, false, false, false)]
    [InlineData("read", false, false, false, false, false)]
    [InlineData("owner", true, false, true, true, true)]
    public async Task WhatThePersonMayDoFollowsTheirAccessAndWhetherRulesChooseTheEntries(string access, bool smart, bool editEntries, bool manage, bool _, bool rules)
    {
        var (vm, _, _, _) = Open(Playlist(7, "Weekend", access: access, smart: smart));
        await vm.AppearAsync();
        Assert.Equal((editEntries, manage, rules), (vm.CanEditEntries, vm.CanManage, vm.CanEditRules));
        Assert.Equal(manage, vm.CreateShares() is not null);
        Assert.Equal(rules, vm.CreateRulesEditor() is not null);
    }

    [Fact]
    public async Task AKidOnlyReadsAndPlays()
    {
        var (vm, _, _, _) = Open(Playlist(7, "Weekend", access: "write"), me: Kid());
        await vm.AppearAsync();
        Assert.Equal((false, false, false), (vm.CanEditEntries, vm.CanManage, vm.CanEditRules));
        Assert.True(vm.CanPlay);
    }

    [Fact]
    public async Task APartlyPlayedPlaylistResumesAtItsPlaceAndMarksTheCurrentEntry()
    {
        var (vm, server, trail, _) = Open(progress: Progress(7, "resuming", 1, 3, 2, 2));
        await vm.AppearAsync();
        Assert.Equal(("Resume", "2 of 3 · Brazil", true), (vm.PlayLabel, vm.PlaySpan, vm.HasProgress));
        Assert.Equal([false, true, false], vm.Entries.Select(r => r.IsCurrent));
        Assert.Contains(server.Sent("GET", $"{Base}/{{id}}/play-order"), s => s.Query.Contains("offset=1") && s.Query.Contains("limit=1"));
        Assert.Equal(P(2), vm.PlayItemId);

        await vm.PlayCommand.ExecuteAsync(null);
        var play = Played(trail);
        Assert.Equal((P(2), P(902), P(7), 1, null), (play.ItemId, play.EditionId, play.PlaylistId, play.Index, play.PositionMs));
    }

    [Fact]
    public async Task AFinishedPlaylistPlaysAgainFromTheTop()
    {
        var (vm, _, _, _) = Open(progress: Progress(7, "complete", 3, 3, 3, 3));
        await vm.AppearAsync();
        Assert.Equal(("Play", "1 of 3 · Alien", false), (vm.PlayLabel, vm.PlaySpan, vm.HasProgress));
        Assert.DoesNotContain(vm.Entries, r => r.IsCurrent);
    }

    [Fact]
    public async Task ShuffleQueuesEveryTitleOnceWithoutMovingThePlace()
    {
        var (vm, _, trail, _) = Open();
        vm.Random = new Random(3);
        await vm.AppearAsync();
        await vm.ShuffleCommand.ExecuteAsync(null);
        var play = Played(trail);
        Assert.Null(play.PlaylistId);
        Assert.Null(play.Index);
        Assert.Equal(0, play.PositionMs);
        Assert.Equal(2, play.Queue!.Count);
        Assert.Equal([P(1), P(2), P(3)], play.Queue.Append(play.ItemId).Order());
    }

    [Fact]
    public async Task PlayingFromAnEntryStartsAtTheRowItsEarlierEntriesLeaveOff()
    {
        var entries = new[] { Entry(1, "Lost", "show", 2), Entry(2, "Brazil"), Entry(3, "Casino") };
        var order = new[] { Row(1, 11, "Lost 1"), Row(1, 12, "Lost 2"), Row(2, 2, "Brazil"), Row(3, 3, "Casino") };
        var (vm, server, trail, _) = Open(Playlist(7, "Mix", count: 4), entries, order);
        await vm.AppearAsync();
        await vm.PlayEntryCommand.ExecuteAsync(vm.Entries[2]);
        var play = Played(trail);
        Assert.Equal((P(3), 3, P(7)), (play.ItemId, play.Index, play.PlaylistId));
        // The guess was right, so the whole play order was never read.
        Assert.DoesNotContain(server.Sent("GET", $"{Base}/{{id}}/play-order"), s => s.Query.Contains("limit=200"));
    }

    [Fact]
    public async Task AnEntryThatCountsWrongIsFoundByScanningThePlayOrder()
    {
        // Entry 1 says one row, but plays two: the guess for entry 2 lands on entry 1's second row.
        var entries = new[] { Entry(1, "Lost", "show", 1), Entry(2, "Brazil") };
        var order = new[] { Row(1, 11, "Lost 1"), Row(1, 12, "Lost 2"), Row(2, 2, "Brazil") };
        var (vm, _, trail, _) = Open(Playlist(7, "Mix", count: 3), entries, order);
        await vm.AppearAsync();
        await vm.PlayEntryCommand.ExecuteAsync(vm.Entries[1]);
        Assert.Equal((P(2), 2), (Played(trail).ItemId, Played(trail).Index));
    }

    [Fact]
    public async Task AnEntryThatPlaysNothingStartsNothing()
    {
        var (vm, _, trail, _) = Open(Playlist(7, "Mix", count: 1), [Entry(1, "Empty", "show", 0), Entry(2, "Brazil")], [Row(2, 2, "Brazil")]);
        await vm.AppearAsync();
        await vm.PlayEntryCommand.ExecuteAsync(vm.Entries[0]);
        Assert.Empty(trail.Routes);
    }

    [Fact]
    public async Task ChoosingARowOpensItsPageAndASongOrVideoPlays()
    {
        var video = "{\"id\":\"" + Id(1005) + "\",\"kind\":\"video\",\"itemId\":\"" + Id(5) + "\",\"itemCount\":1,\"video\":{\"id\":\"" + Id(5) + "\",\"title\":\"Clip\",\"channelTitle\":\"Chan\"}}";
        var row = "{\"entryId\":\"" + Id(1005) + "\",\"itemId\":\"" + Id(5) + "\",\"kind\":\"video\",\"video\":{\"id\":\"" + Id(5) + "\",\"title\":\"Clip\"}}";
        var (vm, _, trail, _) = Open(Playlist(7, "Mix", kind: "youtube", count: 1), [video], [row]);
        await vm.AppearAsync();
        Assert.Null(vm.Entries[0].Route);
        Assert.Equal(("Clip", CardShape.Landscape), (vm.Entries[0].Title, vm.Entries[0].Shape));
        Assert.Equal(new AddTarget(PlaylistKind.Youtube, P(5)), vm.Entries[0].Add);
        await vm.OpenCommand.ExecuteAsync(vm.Entries[0]);
        Assert.Equal(P(5), Played(trail).ItemId);

        var (movies, _, moviesTrail, _) = Open();
        await movies.AppearAsync();
        await movies.OpenCommand.ExecuteAsync(movies.Entries[1]);
        Assert.Equal(new ItemRoute(P(2)), Assert.Single(moviesTrail.Routes));
    }

    [Fact]
    public async Task StartOverRestartsThePlaceThenPlaysTheFirstTitleFromItsStart()
    {
        var (vm, server, trail, _) = Open(progress: Progress(7, "resuming", 1, 3, 2, 2));
        server.Json("PUT", $"{Base}/{{id}}/progress", Progress(7, "next", 0, 3, 1, 1));
        await vm.AppearAsync();
        await vm.StartOverCommand.ExecuteAsync(null);
        var put = JsonDocument.Parse(Assert.Single(server.Sent("PUT", $"{Base}/{{id}}/progress")).Body!).RootElement;
        Assert.Equal((0, Id(1), true), (put.GetProperty("index").GetInt32(), put.GetProperty("itemId").GetString(), put.GetProperty("restart").GetBoolean()));
        var play = Played(trail);
        Assert.Equal((P(1), 0, 0), (play.ItemId, play.Index, play.PositionMs));
    }

    [Fact]
    public async Task SkipToNextMovesThePlacePastTheCurrentRowAndClearForgetsIt()
    {
        var (vm, server, _, signedIn) = Open(progress: Progress(7, "resuming", 1, 3, 2, 2));
        server.Json("PUT", $"{Base}/{{id}}/progress", Progress(7, "next", 2, 3, 3, 3)).Json("DELETE", $"{Base}/{{id}}/progress", "", 204);
        await vm.AppearAsync();
        await vm.SkipToNextCommand.ExecuteAsync(null);
        var put = JsonDocument.Parse(Assert.Single(server.Sent("PUT", $"{Base}/{{id}}/progress")).Body!).RootElement;
        Assert.Equal((1, Id(2), true), (put.GetProperty("index").GetInt32(), put.GetProperty("itemId").GetString(), put.GetProperty("skip").GetBoolean()));

        await vm.ClearProgressCommand.ExecuteAsync(null);
        Assert.Single(server.Sent("DELETE", $"{Base}/{{id}}/progress"));
        // The change's own echo is held: it would only reload what the answer already shows.
        var reads = server.Sent("GET", $"{Base}/{{id}}").Count;
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Progress, PlaylistId = P(7) });
        Assert.Equal(reads, server.Sent("GET", $"{Base}/{{id}}").Count);
    }

    [Fact]
    public async Task RemovingAnEntryDeletesItAndReloads()
    {
        var (vm, server, _, _) = Open();
        server.Json("DELETE", $"{Base}/{{id}}/entries/{{id}}", "", 204);
        await vm.AppearAsync();
        server.Paged($"{Base}/{{id}}/entries", [Three[0], Three[2]]);
        await vm.RemoveEntryCommand.ExecuteAsync(vm.Entries[1]);
        Assert.Contains(Id(1002), Assert.Single(server.Sent("DELETE", $"{Base}/{{id}}/entries/{{id}}")).Path);
        Assert.Equal(["Alien", "Casino"], vm.Entries.Select(r => r.Title));
        Assert.Equal(["1", "2"], vm.Entries.Select(r => r.Number));
    }

    [Fact]
    public async Task MovingAnEntryShowsAtOnceAndSendsItsNewPlace()
    {
        var (vm, server, _, _) = Open();
        server.Json("PUT", $"{Base}/{{id}}/entries/{{id}}", Three[2]);
        await vm.AppearAsync();
        var reads = server.Sent("GET", $"{Base}/{{id}}/entries").Count;
        await vm.MoveEntryAsync(vm.Entries[2], 0);
        Assert.Equal(["Casino", "Alien", "Brazil"], vm.Entries.Select(r => r.Title));
        Assert.Equal(["1", "2", "3"], vm.Entries.Select(r => r.Number));
        var sent = Assert.Single(server.Sent("PUT", $"{Base}/{{id}}/entries/{{id}}"));
        Assert.Contains(Id(1003), sent.Path);
        var body = JsonDocument.Parse(sent.Body!).RootElement;
        Assert.Equal((0, Id(3)), (body.GetProperty("position").GetInt32(), body.GetProperty("itemId").GetString()));
        Assert.Equal(reads, server.Sent("GET", $"{Base}/{{id}}/entries").Count);
    }

    [Fact]
    public async Task AMoveTheServerRefusesIsShownAsRefusedAndTheListIsReread()
    {
        var (vm, server, _, _) = Open();
        server.On("PUT", $"{Base}/{{id}}/entries/{{id}}", _ => FakeServer.Refusal(409, "smart_playlist", "A smart playlist follows its rules."));
        await vm.AppearAsync();
        await vm.MoveEntryAsync(vm.Entries[2], 0);
        Assert.Equal("A smart playlist follows its rules.", vm.ActionError);
        Assert.Equal(["Alien", "Brazil", "Casino"], vm.Entries.Select(r => r.Title));
    }

    [Fact]
    public async Task RenamingSendsTheTrimmedNameAndKindAndABlankNameSendsNothing()
    {
        var (vm, server, _, _) = Open();
        server.Json("PUT", $"{Base}/{{id}}", Playlist(7, "Friday"));
        await vm.AppearAsync();
        Assert.False(await vm.RenameAsync("   "));
        Assert.Empty(server.Sent("PUT", $"{Base}/{{id}}"));
        Assert.True(await vm.RenameAsync("  Friday  "));
        var body = JsonDocument.Parse(Assert.Single(server.Sent("PUT", $"{Base}/{{id}}")).Body!).RootElement;
        Assert.Equal(("Friday", "movies"), (body.GetProperty("name").GetString(), body.GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task DeletingGoesBackAndARefusalStaysAndSaysWhy()
    {
        var (vm, server, trail, _) = Open();
        await vm.AppearAsync();
        Assert.Equal("Delete “Weekend”?", vm.DeleteQuestion);
        server.On("DELETE", $"{Base}/{{id}}", _ => FakeServer.Refusal(409, "in_use", "A station plays this playlist."));
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(("A station plays this playlist.", 0), (vm.ActionError, trail.Backs));
        server.Json("DELETE", $"{Base}/{{id}}", "", 204);
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal((null, 1), (vm.ActionError, trail.Backs));
    }

    [Fact]
    public async Task EntriesArePagedAndAReloadKeepsWhatWasLoaded()
    {
        var many = Enumerable.Range(1, 250).Select(n => Entry(n, $"Movie {n}")).ToArray();
        var (vm, server, _, _) = Open(Playlist(7, "Big", count: 250), many, ThreeRows);
        await vm.AppearAsync();
        Assert.Equal((100, true), (vm.Entries.Count, vm.HasMore));
        await vm.LoadMoreAsync();
        Assert.Equal((200, true, "200"), (vm.Entries.Count, vm.HasMore, vm.Entries[^1].Number));
        await vm.ReloadAsync();
        Assert.Equal(200, vm.Entries.Count);
        await vm.LoadMoreAsync();
        await vm.LoadMoreAsync();
        Assert.Equal((250, false), (vm.Entries.Count, vm.HasMore));
        Assert.DoesNotContain(server.Sent("GET", $"{Base}/{{id}}/entries"), s => s.Query.Contains("offset=250"));
    }

    [Fact]
    public async Task OnlyEventsOfThisPlaylistAndItsTitlesReloadItWhileShown()
    {
        var (vm, server, _, signedIn) = Open();
        await vm.AppearAsync();
        int Reads() => server.Sent("GET", $"{Base}/{{id}}").Count;
        Assert.Equal(1, Reads());

        signedIn.Live.Dispatch(new Event { Kind = EventKind.Playlist, PlaylistId = P(8) });
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Progress, PlaylistId = P(8) });
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = P(99) });
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Station, StationId = P(7) });
        Assert.Equal(1, Reads());

        signedIn.Live.Dispatch(new Event { Kind = EventKind.Playlist, PlaylistId = P(7) });
        await Until(() => Reads() == 2);
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Progress, PlaylistId = P(7) });
        await Until(() => Reads() == 3);
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = P(2) });
        await Until(() => Reads() == 4);

        vm.Disappear();
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Playlist, PlaylistId = P(7) });
        Assert.Equal(4, Reads());
        await vm.AppearAsync();
        Assert.Equal(5, Reads());
    }

    [Fact]
    public async Task APlaylistThatIsGoneFailsTheFirstLoadWithWhyAndAReloadKeepsWhatShowed()
    {
        var (vm, server, _, _) = Open();
        await vm.AppearAsync();
        server.Json("GET", $"{Base}/{{id}}", """{"code":"not_found","message":"No such playlist."}""", 404);
        await vm.ReloadAsync();
        Assert.Equal(("Weekend", null), (vm.Name, vm.Error));
    }

    [Fact]
    public async Task FavoriteReadsWhetherItIsOneAndTogglesIt()
    {
        var (vm, server, _, _) = Open();
        server.Json("GET", $"/profiles/{Profile}/favorites/{{id}}", $$"""{"itemId":"{{Id(7)}}","kind":"playlist","createdAt":"2026-01-02T03:04:05Z"}""")
            .Json("PUT", $"/profiles/{Profile}/favorites/{{id}}", "", 204)
            .Json("DELETE", $"/profiles/{Profile}/favorites/{{id}}", "", 204);
        await vm.AppearAsync();
        Assert.Equal((true, "Unfavorite"), (vm.IsFavorite, vm.FavoriteLabel));
        Assert.Contains(Id(7), Assert.Single(server.Sent("GET", $"/profiles/{Profile}/favorites/{{id}}")).Path);

        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.Single(server.Sent("DELETE", $"/profiles/{Profile}/favorites/{{id}}"));
        Assert.Equal((false, "Favorite"), (vm.IsFavorite, vm.FavoriteLabel));
        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.Contains(Id(7), Assert.Single(server.Sent("PUT", $"/profiles/{Profile}/favorites/{{id}}")).Path);
        Assert.True(vm.IsFavorite);
    }

    [Fact]
    public async Task APlaylistThatIsNoFavoriteOffersFavoriteAndARefusalKeepsItAndSaysWhy()
    {
        var (vm, server, _, _) = Open();
        server.On("PUT", $"/profiles/{Profile}/favorites/{{id}}", _ => FakeServer.Refusal(404, "not_found", "No such playlist."));
        await vm.AppearAsync();
        Assert.Equal((false, "Favorite"), (vm.IsFavorite, vm.FavoriteLabel));
        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.Equal((false, "No such playlist."), (vm.IsFavorite, vm.ActionError));
    }

    [Theory]
    [InlineData(40, "Mark as Watched", true)]
    [InlineData(100, "Mark as Unwatched", false)]
    [InlineData(0, "Mark as Watched", true)]
    public async Task WatchedMarksEveryRowOfThePlayOrderThroughThePlaylist(int step, string label, bool marks)
    {
        var (vm, server, _, _) = Open(Playlist(7, "Weekend", extra: $",\"watchStep\":{step}"));
        server.Json("PUT", $"/profiles/{Profile}/watch-state/batch", "", 204);
        await vm.AppearAsync();
        Assert.Equal((true, label), (vm.CanMarkWatched, vm.WatchedLabel));
        var reads = server.Sent("GET", $"{Base}/{{id}}").Count;

        await vm.ToggleWatchedCommand.ExecuteAsync(null);
        var body = JsonDocument.Parse(Assert.Single(server.Sent("PUT", $"/profiles/{Profile}/watch-state/batch")).Body!).RootElement;
        Assert.Equal([Id(7)], body.GetProperty("itemIds").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(marks, body.GetProperty("watched").GetBoolean());
        Assert.Equal(reads + 1, server.Sent("GET", $"{Base}/{{id}}").Count);
    }

    [Theory]
    [InlineData("music", ",\"watchStep\":40")]
    [InlineData("movies", "")]
    public async Task AMusicPlaylistOrOneWithoutAWatchStepOffersNoWatched(string kind, string extra)
    {
        var (vm, _, _, _) = Open(Playlist(7, "Weekend", kind, extra: extra));
        await vm.AppearAsync();
        Assert.False(vm.CanMarkWatched);
    }

    [Fact]
    public async Task AWatchedMarkTheServerRefusesSaysWhy()
    {
        var (vm, server, _, _) = Open(Playlist(7, "Weekend", extra: ",\"watchStep\":40"));
        server.On("PUT", $"/profiles/{Profile}/watch-state/batch", _ => FakeServer.Refusal(400, "invalid", "Nothing to mark."));
        await vm.AppearAsync();
        await vm.ToggleWatchedCommand.ExecuteAsync(null);
        Assert.Equal(("Nothing to mark.", "Mark as Watched"), (vm.ActionError, vm.WatchedLabel));
    }

    private static string Title(int n, string kind, int step, string extra = "") =>
        $$"""{"id":"{{Id(1000 + n)}}","kind":"{{kind}}","itemId":"{{Id(n)}}","editionId":"{{Id(900 + n)}}","itemCount":1,"durationMs":6000000,"watchStep":{{step}},"item":{{Item(n, "T" + n, kind)}}{{extra}}}""";

    private static string State(int item, long position, int edition, bool watched = false) =>
        $$"""{"itemId":"{{Id(item)}}","positionMs":{{position}},"editionId":"{{Id(edition)}}","watched":{{(watched ? "true" : "false")}},"playCount":0,"changedAt":"2026-01-02T03:04:05Z"}""";

    [Fact]
    public async Task ARowsBarIsItsSavedPlaceInItsOwnEditionAVideosPositionOrAContainersWatchStep()
    {
        var video = $$$"""{"id":"{{{Id(1005)}}}","kind":"video","itemId":"{{{Id(5)}}}","itemCount":1,"durationMs":120000,"watchStep":25,"video":{"id":"{{{Id(5)}}}","title":"Clip","channelTitle":"Chan","watched":false,"positionMs":30000,"durationMs":120000}}""";
        var show = $$"""{"id":"{{Id(1004)}}","kind":"show","itemId":"{{Id(4)}}","itemCount":6,"durationMs":6000000,"watchStep":40,"item":{{Item(4, "Lost", "show")}}}""";
        var entries = new[] { Title(1, "movie", 25), Title(2, "movie", 35), Title(3, "episode", 100), show, video, Title(6, "movie", 0) };
        var (vm, server, _, _) = Open(Playlist(7, "Mix", count: 11), entries, features: [RabbitEars.Core.Server.ServerFeatures.WatchStateFilters]);
        // Movie 2's place is in another edition than its entry plays; episode 3 is watched and played again.
        server.Json("GET", $"/profiles/{Profile}/watch-state", Page(State(1, 1_500_000, 901), State(2, 3_000_000, 999), State(3, 3_000_000, 903, watched: true)));
        await vm.AppearAsync();

        Assert.Equal([25.0, 0, 50, 40, 25, 0], vm.Entries.Select(r => r.Progress));
        Assert.Equal([true, false, true, true, true, false], vm.Entries.Select(r => r.HasProgress));
        var query = Assert.Single(server.Sent("GET", $"/profiles/{Profile}/watch-state")).Query;
        Assert.Equal([Id(1), Id(2), Id(3), Id(6)], System.Text.RegularExpressions.Regex.Matches(query, "itemIds=([0-9a-f-]{36})").Select(m => m.Groups[1].Value));
    }

    [Fact]
    public async Task ANextPageOfEntriesReadsItsOwnTitlesStates()
    {
        var many = Enumerable.Range(1, 150).Select(n => Title(n, "movie", 0)).ToArray();
        var (vm, server, _, _) = Open(Playlist(7, "Big", count: 150), many, features: [RabbitEars.Core.Server.ServerFeatures.WatchStateFilters]);
        server.On("GET", $"/profiles/{Profile}/watch-state", sent =>
            FakeServer.Answer(200, sent.Query.Contains(Id(120)) ? Page(State(120, 3_000_000, 1020)) : Page()));
        await vm.AppearAsync();
        await vm.LoadMoreAsync();
        Assert.Equal((150, 50.0), (vm.Entries.Count, vm.Entries[119].Progress));
        Assert.Equal([100, 50], server.Sent("GET", $"/profiles/{Profile}/watch-state").Select(s => System.Text.RegularExpressions.Regex.Matches(s.Query, "itemIds=").Count));
    }

    [Fact]
    public async Task AServerWithoutWatchStateFiltersOrWhoseStatesDoNotReadKeepsTheWatchStepBar()
    {
        var entries = new[] { Title(1, "movie", 35), Title(2, "movie", 100) };
        var (old, oldServer, _, _) = Open(Playlist(7, "Mix", count: 2), entries);
        await old.AppearAsync();
        Assert.Equal([35.0, 0], old.Entries.Select(r => r.Progress));
        Assert.Empty(oldServer.Sent("GET", $"/profiles/{Profile}/watch-state"));

        var (vm, server, _, _) = Open(Playlist(7, "Mix", count: 2), entries, features: [RabbitEars.Core.Server.ServerFeatures.WatchStateFilters]);
        server.On("GET", $"/profiles/{Profile}/watch-state", _ => FakeServer.Refusal(500, "internal"));
        await vm.AppearAsync();
        Assert.Null(vm.Error);
        Assert.Equal([35.0, 0], vm.Entries.Select(r => r.Progress));
    }

    [Fact]
    public async Task AMusicPlaylistHandsItsSongsToThePlayerFromTheTopFromASongOrShuffled()
    {
        var entries = new[] { Entry(1, "x", "song"), Entry(2, "y", "song"), Entry(3, "z", "song") }.Select((e, i) =>
            $$"""{"id":"{{Id(1001 + i)}}","kind":"song","itemId":"{{Id(1 + i)}}","itemCount":1,"song":{{Song(1 + i, "Song " + (1 + i))}}}""").ToArray();
        var order = new[] { MusicRow(1, 1, "Song 1"), MusicRow(2, 2, "Song 2"), MusicRow(3, 3, "Song 3") };
        var (vm, server, trail, _) = Open(Playlist(7, "Road", "music"), entries, order);
        var played = new List<MusicPlaylistPlay>();
        vm.MusicPlayRequested += played.Add;
        await vm.AppearAsync();
        Assert.Equal(("Play", null, true), (vm.PlayLabel, vm.PlaySpan, vm.CanPlay));
        Assert.Null(vm.PlayItemId);
        Assert.Empty(server.Sent("GET", $"{Base}/{{id}}/progress"));
        Assert.Equal(("Song 1", "Ann · Hits"), (vm.Entries[0].Title, vm.Entries[0].Detail));

        await vm.PlayCommand.ExecuteAsync(null);
        await vm.PlayEntryCommand.ExecuteAsync(vm.Entries[2]);
        await vm.ShuffleCommand.ExecuteAsync(null);
        Assert.Equal([(0, false), (2, false), (0, true)], played.Select(p => (p.Start, p.Shuffled)));
        Assert.All(played, p => Assert.Equal((P(7), "Road", 3), (p.PlaylistId, p.Name, p.Songs.Count)));
        Assert.Empty(trail.Routes);
    }

    [Fact]
    public async Task AMusicPlaylistFromItsScreenPlaysInTheSessionsMusicPlayer()
    {
        var entries = new[] { 1, 2 }.Select(n =>
            $$"""{"id":"{{Id(1000 + n)}}","kind":"song","itemId":"{{Id(n)}}","itemCount":1,"song":{{Song(n, "Song " + n)}}}""").ToArray();
        var (_, server, _, signedIn) = Open(Playlist(7, "Road", "music"), entries, [MusicRow(1, 1, "Song 1"), MusicRow(2, 2, "Song 2")]);
        server.On("POST", "/playback/sessions", s =>
            FakeServer.Answer(201, Music.MusicPlayerTests.Stream(Music.MusicPlayerTests.Session(s.Json.GetProperty("itemId").GetGuid()), 0)));
        using var music = new RabbitEars.Core.Music.MusicPlayer(signedIn, new Music.FakeAudio(), _ => Task.FromResult(new CapabilitySnapshot()));
        var vm = Assert.IsType<PlaylistViewModel>(Screens.Create(new PlaylistRoute(P(7)), signedIn));
        await vm.AppearAsync();

        await vm.PlayEntryCommand.ExecuteAsync(vm.Entries[1]);
        await music.PauseAsync();

        Assert.Equal(P(2), Assert.Single(server.Sent("POST", "/playback/sessions")).Json.GetProperty("itemId").GetGuid());
        Assert.Equal("Playing from Road", music.PlayingFrom);
    }

    [Fact]
    public async Task EachEntryAddsWhatItStandsForToItsKindOfPlaylist()
    {
        var collection = "{\"id\":\"" + Id(1004) + "\",\"kind\":\"collection\",\"collectionId\":\"" + Id(4) + "\",\"itemCount\":2}";
        var (vm, _, _, _) = Open(entries: [Entry(1, "Alien", extra: ",\"editionId\":\"" + Id(901) + "\""), Entry(2, "Lost", "episode"), collection]);
        await vm.AppearAsync();
        Assert.Equal(
            [new(PlaylistKind.Movies, P(1)), new(PlaylistKind.Tv, P(2)), new AddTarget(PlaylistKind.Movies, CollectionId: P(4))],
            vm.Entries.Select(e => e.Add));
    }

    [Fact]
    public async Task APlaylistAddsWhatItsEntriesStandForOnceOneIsATitle()
    {
        var collection = "{\"id\":\"" + Id(1004) + "\",\"kind\":\"collection\",\"collectionId\":\"" + Id(4) + "\",\"itemCount\":2}";
        var (vm, _, _, _) = Open(entries: [collection]);
        await vm.AppearAsync();
        Assert.Null(vm.Adds);
        var (full, _, _, _) = Open(entries: [collection, Entry(2, "Brazil")]);
        var changed = new List<string?>();
        full.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        await full.AppearAsync();
        Assert.Equal(new AddTarget(PlaylistKind.Movies, PlaylistId: P(7)), full.Adds);
        Assert.Contains(nameof(PlaylistViewModel.Adds), changed);
    }
}
