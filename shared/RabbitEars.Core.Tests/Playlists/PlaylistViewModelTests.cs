using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.Fixtures;
using static RabbitEars.Core.Tests.Stations.StationKit;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Playlists;

public class PlaylistViewModelTests
{
    private static readonly string[] Names = ["Alien", "Brazil", "Casino"];

    private sealed record Rig(PlaylistViewModel Vm, FakeServer Server, Trail Trail, SignedIn SignedIn, Guid List, Guid[] Items, Guid[] Entries)
    {
        public Guid Edition(int n) => SignedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT id FROM edition WHERE item_id = ?1", r => ReplicaRows.Id(r, "id")!.Value, Items[n])).GetAwaiter().GetResult().Single();
    }

    /// <summary>The admin's (or the named owner's) list of three movies; the server answers only the place, as it still does.</summary>
    private static async Task<Rig> Open(string kind = "movies", string access = "owner", bool smart = false, Me? me = null, string? progress = null, int titles = 3, Action<Microsoft.Data.Sqlite.SqliteConnection, Guid, Guid[]>? seed = null, string[]? features = null)
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(me ?? AdultMe(), features);
        var (list, items) = (Guid.Empty, new Guid[titles]);
        await WriteAsync(signedIn, (db, _) =>
        {
            for (var n = 0; n < titles; n++) items[n] = SeedTitle(db, n < Names.Length ? Names[n] : $"Movie {n + 1}", kind == "tv" ? "episode" : "movie");
            list = SeedList(db, "Weekend", kind, access == "owner" ? Admin : RabbitEars.Core.Tests.Sync.SyncKit.Kid, smart, items);
            if (access != "owner") SeedShare(db, list, Admin, access);
            seed?.Invoke(db, list, items);
        });
        var entries = await signedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT id FROM playlist_entry WHERE playlist_id = ?1 ORDER BY rank", r => ReplicaRows.Id(r, "id")!.Value, list));
        if (progress is not null) server.Json("GET", $"/profiles/{Admin}/playlists/{list}/progress", progress.Replace("LIST", list.ToString()).Replace("ITEM1", items[1].ToString()).Replace("ENTRY1", entries[1].ToString()).Replace("ITEM2", items.Length > 2 ? items[2].ToString() : "").Replace("ENTRY2", entries.Count > 2 ? entries[2].ToString() : ""));
        return new(new PlaylistViewModel(signedIn, new PlaylistRoute(list)), server, new Trail(signedIn), signedIn, list, items, [.. entries]);
    }

    private static string Place(string status, int index) => $$"""{"playlistId":"LIST","status":"{{status}}","index":{{index}},"count":3,"entryId":"ENTRY1","itemId":"ITEM1"}""";

    private static PlayRequest Played(Trail trail) => Assert.IsType<PlayerRoute>(Assert.Single(trail.Routes)).Request;

    private static async Task<List<JsonElement>> Queued(Rig rig, string operation)
    {
        await rig.SignedIn.Sync.Queue.FlushAsync();
        return [.. rig.Server.Sent("POST", "/sync/actions").SelectMany(s => s.Json.GetProperty("actions").EnumerateArray()).Where(a => a.GetProperty("operationId").GetString() == operation)];
    }

    private static Task<T> Read<T>(Rig rig, string sql, Func<Microsoft.Data.Sqlite.SqliteDataReader, T> read, params object?[] args) =>
        rig.SignedIn.Sync.Replica.ReadAsync(db => db.Rows(sql, read, args).Single());

    [Fact]
    public async Task ShowsTheHeaderAndEntriesAsRowsAndPlaysFromTheTop()
    {
        var rig = await Open();
        await rig.Vm.AppearAsync();
        Assert.Equal(("Weekend", "3 movies · 5h", "Play", "1 of 3 · Alien"), (rig.Vm.Name, rig.Vm.Summary, rig.Vm.PlayLabel, rig.Vm.PlaySpan));
        Assert.Equal(["1", "2", "3"], rig.Vm.Entries.Select(r => r.Number));
        var first = rig.Vm.Entries[0];
        Assert.Equal(("Alien", "1h 40m"), (first.Title, first.Detail));
        Assert.Equal(new ItemRoute(rig.Items[0]), first.Route);
        Assert.False(rig.Vm.HasProgress);
        Assert.Equal(rig.Items[0], rig.Vm.PlayItemId);

        await rig.Vm.PlayCommand.ExecuteAsync(null);

        var play = Played(rig.Trail);
        Assert.Equal((rig.Items[0], rig.Edition(0), rig.List, 0, null), (play.ItemId, play.EditionId, play.PlaylistId, play.Index, play.PositionMs));
    }

    [Theory]
    [InlineData(0, null, "Start", 0)]
    [InlineData(1, null, "Continue", 1)]
    [InlineData(3, null, "Rewatch", 0)]
    [InlineData(1, "next", "Continue", 1)]
    public async Task OnAServerWithRunsAPlaylistsButtonStartsContinuesOrRewatchesAndSendsNoShowId(int watched, string? place, string label, int plays)
    {
        var rig = await Open(progress: place is null ? null : Place(place, 1), features: ["show-runs"], seed: (db, _, items) =>
        {
            foreach (var item in items.Take(watched))
                db.Execute($"INSERT OR REPLACE INTO {ReplicaPeople.Stored("watch_state")} (account_id, item_id, position_ms, watched, play_count, last_played_at, changed_at) VALUES (?1, ?2, 0, 1, 1, 1, 1)", Admin, item);
        });
        await rig.Vm.AppearAsync();

        Assert.Equal((label, "Dismiss"), (rig.Vm.PlayLabel, rig.Vm.ClearLabel));
        await rig.Vm.PlayCommand.ExecuteAsync(null);

        var play = Played(rig.Trail);
        Assert.Equal((rig.Items[plays], rig.List, plays, null), (play.ItemId, play.PlaylistId, play.Index, play.ShowId));
    }

    [Fact]
    public async Task OnAServerWithoutRunsAPlaylistKeepsPlayResumeAndClearProgress()
    {
        var rig = await Open(progress: Place("next", 1));
        await rig.Vm.AppearAsync();

        Assert.Equal(("Resume", "Clear progress"), (rig.Vm.PlayLabel, rig.Vm.ClearLabel));
    }

    [Theory]
    [InlineData("owner", false, true, true, false)]
    [InlineData("write", false, true, false, false)]
    [InlineData("read", false, false, false, false)]
    [InlineData("owner", true, false, true, true)]
    public async Task WhatThePersonMayDoFollowsTheirAccessAndWhetherRulesChooseTheEntries(string access, bool smart, bool editEntries, bool manage, bool rules)
    {
        var rig = await Open(access: access, smart: smart);
        await rig.Vm.AppearAsync();
        Assert.Equal((editEntries, manage, rules), (rig.Vm.CanEditEntries, rig.Vm.CanManage, rig.Vm.CanEditRules));
        Assert.Equal(manage, rig.Vm.CreateShares() is not null);
        Assert.Equal(rules, rig.Vm.CreateRulesEditor() is not null);
    }

    [Fact]
    public async Task AKidOnlyReadsAndPlays()
    {
        var rig = await Open(access: "write", me: KidMe(), seed: (db, _, items) =>
        {
            foreach (var item in items) db.Execute("UPDATE item SET audience = 'kids', shown_audience = 'kids', kids_content = 1 WHERE id = ?1", item);
        });
        await rig.Vm.AppearAsync();
        Assert.Equal((false, false, false), (rig.Vm.CanEditEntries, rig.Vm.CanManage, rig.Vm.CanEditRules));
        Assert.True(rig.Vm.CanPlay);
    }

    [Fact]
    public async Task APartlyPlayedPlaylistResumesAtItsPlaceAndMarksTheCurrentEntry()
    {
        var rig = await Open(progress: Place("resuming", 1));
        await rig.Vm.AppearAsync();
        Assert.Equal(("Resume", "2 of 3 · Brazil", true), (rig.Vm.PlayLabel, rig.Vm.PlaySpan, rig.Vm.HasProgress));
        Assert.Equal([false, true, false], rig.Vm.Entries.Select(r => r.IsCurrent));
        Assert.Equal(rig.Items[1], rig.Vm.PlayItemId);

        await rig.Vm.PlayCommand.ExecuteAsync(null);

        var play = Played(rig.Trail);
        Assert.Equal((rig.Items[1], rig.Edition(1), rig.List, 1, null), (play.ItemId, play.EditionId, play.PlaylistId, play.Index, play.PositionMs));
    }

    [Fact]
    public async Task AFinishedPlaylistPlaysAgainFromTheTop()
    {
        var rig = await Open(progress: Place("complete", 3));
        await rig.Vm.AppearAsync();
        Assert.Equal(("Play", "1 of 3 · Alien", false), (rig.Vm.PlayLabel, rig.Vm.PlaySpan, rig.Vm.HasProgress));
        Assert.DoesNotContain(rig.Vm.Entries, r => r.IsCurrent);
    }

    [Fact]
    public async Task ThePlaceFallsBackToTheReplicasWhenTheServerCannotAnswer()
    {
        var rig = await Open();
        await WriteAsync(rig.SignedIn, (db, _) => db.Execute("INSERT INTO playlist_progress (account_id, playlist_id, entry_id, item_id, seq, started_at, changed_at) VALUES (?1, ?2, ?3, ?4, 1, 1, 1)",
            Admin, rig.List, rig.Entries[1], rig.Items[1]));
        rig.Server.On("GET", $"/profiles/{Admin}/playlists/{rig.List}/progress", _ => FakeServer.Refusal(503, "unavailable", "Away."));
        await rig.Vm.AppearAsync();
        Assert.Equal(("Resume", "2 of 3 · Brazil"), (rig.Vm.PlayLabel, rig.Vm.PlaySpan));
    }

    [Fact]
    public async Task ShuffleQueuesEveryTitleOnceWithoutMovingThePlace()
    {
        var rig = await Open();
        rig.Vm.Random = new Random(3);
        await rig.Vm.AppearAsync();
        await rig.Vm.ShuffleCommand.ExecuteAsync(null);
        var play = Played(rig.Trail);
        Assert.Null(play.PlaylistId);
        Assert.Null(play.Index);
        Assert.Equal(0, play.PositionMs);
        Assert.Equal(2, play.Queue!.Count);
        Assert.Equal(rig.Items.Order(), play.Queue.Append(play.ItemId).Order());
        Assert.Empty(await Queued(rig, "putPlaylistProgress"));
    }

    [Fact]
    public async Task PlayingFromAnEntryStartsAtTheRowItsEarlierEntriesLeaveOff()
    {
        Guid lost = default;
        var rig = await Open(titles: 2, seed: (db, list, _) =>
        {
            lost = SeedTitle(db, "Lost", "show");
            SeedTitle(db, "Lost 1", "episode", parent: lost, number: 1);
            SeedTitle(db, "Lost 2", "episode", parent: lost, number: 2);
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, 'Zz', 1)", Guid.CreateVersion7(), list, lost);
        });
        await rig.Vm.AppearAsync();
        Assert.Equal(["Lost", "Alien", "Brazil"], rig.Vm.Entries.Select(e => e.Title));

        await rig.Vm.PlayEntryCommand.ExecuteAsync(rig.Vm.Entries[2]);

        var play = Played(rig.Trail);
        Assert.Equal((rig.Items[1], 3, rig.List), (play.ItemId, play.Index, play.PlaylistId));
    }

    [Fact]
    public async Task AnEntryThatPlaysNothingStartsNothing()
    {
        var rig = await Open(titles: 1, seed: (db, list, _) =>
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, 'Zz', 1)", Guid.CreateVersion7(), list, SeedTitle(db, "Empty", "show")));
        await rig.Vm.AppearAsync();
        await rig.Vm.PlayEntryCommand.ExecuteAsync(rig.Vm.Entries[0]);
        Assert.Empty(rig.Trail.Routes);
    }

    [Fact]
    public async Task ChoosingARowOpensItsPageAndAVideoPlays()
    {
        var youtube = await Open("youtube", titles: 0, seed: (db, list, _) =>
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, 'a0', 1)", Guid.CreateVersion7(), list,
                SeedTitle(db, "Clip", "video", parent: SeedTitle(db, "Chan", "channel"))));
        await youtube.Vm.AppearAsync();
        var clip = youtube.Vm.Entries[0];
        Assert.Null(clip.Route);
        Assert.Equal("Clip", clip.Title);
        Assert.Equal(PlaylistKind.Youtube, clip.Add!.Kind);
        await youtube.Vm.OpenCommand.ExecuteAsync(clip);
        Assert.Equal(clip.Add.ItemId, Played(youtube.Trail).ItemId);

        var movies = await Open();
        await movies.Vm.AppearAsync();
        await movies.Vm.OpenCommand.ExecuteAsync(movies.Vm.Entries[1]);
        Assert.Equal(new ItemRoute(movies.Items[1]), Assert.Single(movies.Trail.Routes));
    }

    [Fact]
    public async Task StartOverRestartsThePlaceThenPlaysTheFirstTitleFromItsStart()
    {
        var rig = await Open(progress: Place("resuming", 1));
        await rig.Vm.AppearAsync();

        await rig.Vm.StartOverCommand.ExecuteAsync(null);

        var put = Assert.Single(await Queued(rig, "putPlaylistProgress")).GetProperty("body");
        Assert.Equal((0, rig.Items[0].ToString(), true), (put.GetProperty("index").GetInt32(), put.GetProperty("itemId").GetString(), put.GetProperty("restart").GetBoolean()));
        Assert.Equal(rig.Items[0], await Read(rig, "SELECT item_id FROM playlist_progress WHERE playlist_id = ?1", r => ReplicaRows.Id(r, "item_id")!.Value, rig.List));
        var play = Played(rig.Trail);
        Assert.Equal((rig.Items[0], 0, 0), (play.ItemId, play.Index, play.PositionMs));
    }

    [Fact]
    public async Task SkipToNextMovesThePlacePastTheCurrentRowAndClearForgetsIt()
    {
        var rig = await Open(progress: Place("resuming", 1));
        await rig.Vm.AppearAsync();

        await rig.Vm.SkipToNextCommand.ExecuteAsync(null);

        var put = Assert.Single(await Queued(rig, "putPlaylistProgress")).GetProperty("body");
        Assert.Equal((1, rig.Items[1].ToString(), true), (put.GetProperty("index").GetInt32(), put.GetProperty("itemId").GetString(), put.GetProperty("skip").GetBoolean()));
        Assert.Equal(rig.Items[2], await Read(rig, "SELECT item_id FROM playlist_progress WHERE playlist_id = ?1", r => ReplicaRows.Id(r, "item_id")!.Value, rig.List));

        await rig.Vm.ClearProgressCommand.ExecuteAsync(null);

        Assert.Single(await Queued(rig, "deletePlaylistProgress"));
        Assert.Equal(0, await Read(rig, "SELECT count(*) FROM playlist_progress WHERE playlist_id = ?1", r => r.GetInt64(0), rig.List));
    }

    [Fact]
    public async Task RemovingAnEntryQueuesItsRemovalAndShowsTheRest()
    {
        var rig = await Open();
        await rig.Vm.AppearAsync();

        await rig.Vm.RemoveEntryCommand.ExecuteAsync(rig.Vm.Entries[1]);

        var removed = Assert.Single(await Queued(rig, "removePlaylistEntry"));
        Assert.Contains(rig.Entries[1].ToString(), removed.GetProperty("path").GetString());
        Assert.Equal(["Alien", "Casino"], rig.Vm.Entries.Select(r => r.Title));
        Assert.Equal(["1", "2"], rig.Vm.Entries.Select(r => r.Number));
    }

    [Fact]
    public async Task MovingAnEntryShowsAtOnceAndQueuesItsNewRank()
    {
        var rig = await Open();
        await rig.Vm.AppearAsync();

        await rig.Vm.MoveEntryAsync(rig.Vm.Entries[2], 0);

        Assert.Equal(["Casino", "Alien", "Brazil"], rig.Vm.Entries.Select(r => r.Title));
        Assert.Equal(["1", "2", "3"], rig.Vm.Entries.Select(r => r.Number));
        var sent = Assert.Single(await Queued(rig, "replacePlaylistEntry"));
        Assert.Contains(rig.Entries[2].ToString(), sent.GetProperty("path").GetString());
        var body = sent.GetProperty("body");
        Assert.Equal(rig.Items[2].ToString(), body.GetProperty("itemId").GetString());
        Assert.True(string.CompareOrdinal(body.GetProperty("rank").GetString(), "a0") < 0);
    }

    [Fact]
    public async Task RenamingQueuesTheTrimmedNameAndKindAndABlankNameQueuesNothing()
    {
        var rig = await Open();
        await rig.Vm.AppearAsync();
        Assert.False(await rig.Vm.RenameAsync("   "));
        Assert.Empty(await Queued(rig, "replacePlaylist"));

        Assert.True(await rig.Vm.RenameAsync("  Friday  "));

        var body = Assert.Single(await Queued(rig, "replacePlaylist")).GetProperty("body");
        Assert.Equal(("Friday", "movies"), (body.GetProperty("name").GetString(), body.GetProperty("kind").GetString()));
        Assert.Equal("Friday", rig.Vm.Name);
    }

    [Fact]
    public async Task DeletingGoesBackAndAStationPlayingItRefusesAndSaysWhy()
    {
        var rig = await Open();
        await WriteAsync(rig.SignedIn, (db, changes) =>
        {
            db.Execute("INSERT INTO station (id, account_id, owner_id, playlist_id, name) VALUES (?1, ?2, ?2, ?3, 'Late')", Guid.CreateVersion7(), Admin, rig.List);
        });
        await rig.Vm.AppearAsync();
        Assert.Equal("Delete “Weekend”?", rig.Vm.DeleteQuestion);

        await rig.Vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(("A station plays this playlist. Delete the station or give it another playlist first.", 0), (rig.Vm.ActionError, rig.Trail.Backs));

        await WriteAsync(rig.SignedIn, (db, _) => db.Execute("DELETE FROM station"));
        await rig.Vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal((null, 1), (rig.Vm.ActionError, rig.Trail.Backs));
        Assert.Empty(await rig.SignedIn.Sync.Replica.ReadAsync(db => PlaylistRows.Listing(db, Admin)));
        Assert.Single(await Queued(rig, "deletePlaylist"));
    }

    [Fact]
    public async Task EveryEntryIsShown()
    {
        var rig = await Open(titles: 250);
        await rig.Vm.AppearAsync();
        Assert.Equal((250, "250"), (rig.Vm.Entries.Count, rig.Vm.Entries[^1].Number));
    }

    [Fact]
    public async Task OnlyChangesToThisPlaylistAndItsTitlesReloadItWhileShown()
    {
        var rig = await Open();
        rig.Server.On("GET", $"/profiles/{Admin}/playlists/{rig.List}/progress", _ => FakeServer.Refusal(503, "unavailable", "Away."));
        await rig.Vm.AppearAsync();

        // A change of another playlist, and of an unrelated title, leave it be.
        await WriteAsync(rig.SignedIn, (db, changes) =>
        {
            db.Execute("UPDATE playlist SET name = 'Renamed' WHERE id = ?1", rig.List);
            changes.Add("playlist", new RowKey(Guid.CreateVersion7()));
        });
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal("Weekend", rig.Vm.Name);

        await WriteAsync(rig.SignedIn, (_, changes) => changes.Add("playlist", new RowKey(rig.List)));
        await Until(() => rig.Vm.Name == "Renamed");

        await WriteAsync(rig.SignedIn, (db, changes) =>
        {
            db.Execute("INSERT INTO playlist_progress (account_id, playlist_id, entry_id, item_id, seq, started_at, changed_at) VALUES (?1, ?2, ?3, ?4, 1, 1, 1)", Admin, rig.List, rig.Entries[1], rig.Items[1]);
            changes.Add("playlist_progress", new RowKey(Admin, rig.List));
        });
        await Until(() => rig.Vm.HasProgress);

        await WriteAsync(rig.SignedIn, (db, changes) =>
        {
            db.Execute("INSERT INTO watch_state (account_id, item_id, position_ms, watched, play_count, changed_at) VALUES (?1, ?2, 0, 1, 1, 1)", Admin, rig.Items[2]);
            changes.Add("watch_state", new RowKey(Admin, rig.Items[2]));
        });
        await Until(() => rig.Vm.WatchStep != 0);

        rig.Vm.Disappear();
        await WriteAsync(rig.SignedIn, (db, changes) =>
        {
            db.Execute("UPDATE playlist SET name = 'Hidden' WHERE id = ?1", rig.List);
            changes.Add("playlist", new RowKey(rig.List));
        });
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal("Renamed", rig.Vm.Name);
        await rig.Vm.AppearAsync();
        Assert.Equal("Hidden", rig.Vm.Name);
    }

    [Fact]
    public async Task APlaylistThatIsGoneFailsTheFirstLoadAndAReloadKeepsWhatShowed()
    {
        var gone = new PlaylistViewModel(new FakeServer().SignIn(AdultMe()), new PlaylistRoute(Guid.CreateVersion7()));
        await gone.AppearAsync();
        Assert.NotNull(gone.Error);

        var rig = await Open();
        await rig.Vm.AppearAsync();
        await WriteAsync(rig.SignedIn, (db, _) => db.Execute("DELETE FROM playlist WHERE id = ?1", rig.List));
        await rig.Vm.ReloadAsync();
        Assert.Equal(("Weekend", null), (rig.Vm.Name, rig.Vm.Error));
    }

    [Fact]
    public async Task FavoriteReadsWhetherItIsOneAndTogglesIt()
    {
        var rig = await Open(seed: (db, list, _) => db.Execute("INSERT INTO favorite_playlist (account_id, playlist_id, created_at) VALUES (?1, ?2, 1)", Admin, list));
        await rig.Vm.AppearAsync();
        Assert.Equal((true, "Unfavorite"), (rig.Vm.IsFavorite, rig.Vm.FavoriteLabel));

        await rig.Vm.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.Equal((false, "Favorite"), (rig.Vm.IsFavorite, rig.Vm.FavoriteLabel));
        Assert.Equal(0, await Read(rig, "SELECT count(*) FROM favorite_playlist", r => r.GetInt64(0)));
        await rig.Vm.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.True(rig.Vm.IsFavorite);

        var queued = await rig.SignedIn.Sync.Queue.FlushAsync();
        var sent = rig.Server.Sent("POST", "/sync/actions").SelectMany(s => s.Json.GetProperty("actions").EnumerateArray()).Select(a => a.GetProperty("operationId").GetString()).ToList();
        Assert.Equal(["deleteFavorite", "putFavorite"], sent);
        _ = queued;
    }

    [Theory]
    [InlineData("none", "Mark as Watched", true)]
    [InlineData("started", "Mark as Watched", true)]
    [InlineData("all", "Mark as Unwatched", false)]
    public async Task WatchedMarksEveryTitleOfThePlayOrder(string state, string label, bool marks)
    {
        var rig = await Open(seed: (db, _, items) =>
        {
            foreach (var (item, n) in items.Select((item, n) => (item, n)))
                if (state == "all" || state == "started" && n == 0)
                    db.Execute("INSERT INTO watch_state (account_id, item_id, position_ms, watched, play_count, changed_at) VALUES (?1, ?2, ?3, ?4, ?4, 1)", Admin, item, state == "all" ? 0 : 1_000_000, state == "all" ? 1 : 0);
        });
        await rig.Vm.AppearAsync();
        Assert.Equal((true, label), (rig.Vm.CanMarkWatched, rig.Vm.WatchedLabel));

        await rig.Vm.ToggleWatchedCommand.ExecuteAsync(null);

        var body = Assert.Single(await Queued(rig, "putWatchStates")).GetProperty("body");
        Assert.Equal(rig.Items.Select(i => i.ToString()), body.GetProperty("itemIds").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(marks, body.GetProperty("watched").GetBoolean());
    }

    [Fact]
    public async Task AMusicPlaylistOffersNoWatched()
    {
        var music = await Open("music", titles: 0);
        await music.Vm.AppearAsync();
        Assert.False(music.Vm.CanMarkWatched);
    }

    [Fact]
    public async Task ARowsBarIsItsSavedPlaceInItsOwnEditionAndAContainerRowHasNone()
    {
        var rig = await Open(titles: 3, seed: (db, list, items) =>
        {
            // Movie 1 is a quarter through its own edition; movie 2's place is in another edition; the episode is watched and played again.
            db.Execute("INSERT INTO watch_state (account_id, item_id, position_ms, watched, play_count, changed_at, edition_id) SELECT ?1, ?2, 1500000, 0, 0, 1, id FROM edition WHERE item_id = ?2", Admin, items[0]);
            db.Execute("INSERT INTO watch_state (account_id, item_id, position_ms, watched, play_count, changed_at, edition_id) VALUES (?1, ?2, 3000000, 0, 0, 1, ?3)", Admin, items[1], Guid.CreateVersion7());
            db.Execute("UPDATE item SET kind = 'episode' WHERE id = ?1", items[2]);
            db.Execute("UPDATE playlist_entry SET edition_id = (SELECT id FROM edition WHERE item_id = playlist_entry.item_id) WHERE playlist_id = ?1", list);
            db.Execute("INSERT INTO watch_state (account_id, item_id, position_ms, watched, play_count, changed_at, edition_id) SELECT ?1, ?2, 3000000, 1, 1, 1, id FROM edition WHERE item_id = ?2", Admin, items[2]);
            var show = SeedTitle(db, "Lost", "show");
            for (var n = 1; n <= 5; n++)
            {
                var episode = SeedTitle(db, $"Lost {n}", "episode", parent: show, number: n);
                if (n <= 2) db.Execute("INSERT INTO watch_state (account_id, item_id, position_ms, watched, play_count, changed_at) VALUES (?1, ?2, 0, 1, 1, 1)", Admin, episode);
            }
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, 'a9', 1)", Guid.CreateVersion7(), list, show);
        });
        await rig.Vm.AppearAsync();

        Assert.Equal([25.0, 0, 50, 0], rig.Vm.Entries.Select(r => r.Progress));
        Assert.Equal([true, false, true, false], rig.Vm.Entries.Select(r => r.HasProgress));
        Assert.Equal(40, rig.Vm.Entries[3].WatchStep);
    }

    [Fact]
    public async Task ASongOrCollectionRowCarriesNoWatchMark()
    {
        var songs = await Open("music", titles: 0, seed: Songs(1));
        await songs.Vm.AppearAsync();
        var movies = await Open(titles: 1, seed: (db, list, _) =>
        {
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Set')", P(4));
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, collection_id, rank, added_at) VALUES (?1, ?2, ?3, 'a9', 1)", Guid.CreateVersion7(), list, P(4));
        });
        await movies.Vm.AppearAsync();
        Assert.Equal(WatchSteps.Watched, songs.Vm.Entries.Single().WatchStep);
        Assert.Equal([WatchSteps.Unwatched, WatchSteps.Watched], movies.Vm.Entries.Select(r => r.WatchStep));
    }

    [Fact]
    public async Task EachEntryAddsWhatItStandsForToItsKindOfPlaylist()
    {
        var rig = await Open(titles: 2, seed: (db, list, items) =>
        {
            db.Execute("UPDATE item SET kind = 'episode' WHERE id = ?1", items[1]);
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Set')", P(4));
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, collection_id, rank, added_at) VALUES (?1, ?2, ?3, 'a9', 1)", Guid.CreateVersion7(), list, P(4));
        });
        await rig.Vm.AppearAsync();
        Assert.Equal(
            [new(PlaylistKind.Movies, rig.Items[0]), new(PlaylistKind.Tv, rig.Items[1]), new AddTarget(PlaylistKind.Movies, CollectionId: P(4))],
            rig.Vm.Entries.Select(e => e.Add));
    }

    [Fact]
    public async Task APlaylistAddsWhatItsEntriesStandForOnceOneIsATitle()
    {
        var onlyCollection = await Open(titles: 0, seed: (db, list, _) =>
        {
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Set')", P(4));
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, collection_id, rank, added_at) VALUES (?1, ?2, ?3, 'a0', 1)", Guid.CreateVersion7(), list, P(4));
        });
        await onlyCollection.Vm.AppearAsync();
        Assert.Null(onlyCollection.Vm.Adds);

        var full = await Open(titles: 1);
        var changed = new List<string?>();
        full.Vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        await full.Vm.AppearAsync();
        Assert.Equal(new AddTarget(PlaylistKind.Movies, PlaylistId: full.List), full.Vm.Adds);
        Assert.Contains(nameof(PlaylistViewModel.Adds), changed);
    }

    private static Action<Microsoft.Data.Sqlite.SqliteConnection, Guid, Guid[]> Songs(int count) => (db, list, _) =>
    {
        var album = SeedTitle(db, "Hits", "album", parent: SeedTitle(db, "Ann", "artist"));
        for (var n = 1; n <= count; n++)
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, ?4, 1)", Guid.CreateVersion7(), list, SeedTitle(db, $"Song {n}", "song", parent: album, number: n), $"a{n}");
    };

    [Fact]
    public async Task ASongEntryStarsItsSongThroughTheQueueAndShowsItsStar()
    {
        var movies = await Open(titles: 1);
        await movies.Vm.AppearAsync();
        Assert.False(movies.Vm.Entries[0].IsSong);

        var rig = await Open("music", titles: 0, seed: Songs(2));
        await rig.Vm.AppearAsync();
        Assert.Equal([(true, false), (true, false)], rig.Vm.Entries.Select(r => (r.IsSong, r.Favorite)));

        await rig.Vm.StarSongCommand.ExecuteAsync(rig.Vm.Entries[1]);

        await Music.MusicPlayerTests.Until(() => rig.Vm.Entries[1].Favorite);
        Assert.False(rig.Vm.Entries[0].Favorite || rig.Vm.IsFavorite);
        var body = Assert.Single(await Queued(rig, "putFavorite"));
        Assert.Contains(rig.Vm.Entries[1].Song.ToString()!, body.ToString());
    }

    [Fact]
    public async Task AMusicPlaylistHandsItsSongsToThePlayerFromTheTopFromASongOrShuffled()
    {
        var rig = await Open("music", titles: 0, seed: Songs(3));
        var played = new List<MusicPlaylistPlay>();
        rig.Vm.MusicPlayRequested += played.Add;
        await rig.Vm.AppearAsync();
        Assert.Equal(("Play", null, true), (rig.Vm.PlayLabel, rig.Vm.PlaySpan, rig.Vm.CanPlay));
        Assert.Null(rig.Vm.PlayItemId);
        Assert.Equal(("Song 1", "Ann · Hits"), (rig.Vm.Entries[0].Title, rig.Vm.Entries[0].Detail));

        await rig.Vm.PlayCommand.ExecuteAsync(null);
        await rig.Vm.PlayEntryCommand.ExecuteAsync(rig.Vm.Entries[2]);
        await rig.Vm.ShuffleCommand.ExecuteAsync(null);

        Assert.Equal([(0, false), (2, false), (0, true)], played.Select(p => (p.Start, p.Shuffled)));
        Assert.All(played, p => Assert.Equal((rig.List, "Weekend", 3), (p.PlaylistId, p.Name, p.Songs.Count)));
        Assert.Empty(rig.Trail.Routes);
        Assert.Empty(rig.Server.Sent("GET", $"/profiles/{Admin}/playlists/{rig.List}/progress"));
    }

    [Fact]
    public async Task AMusicPlaylistFromItsScreenPlaysInTheSessionsMusicPlayer()
    {
        var rig = await Open("music", titles: 0, seed: Songs(2));
        rig.Server.On("POST", "/playback/sessions", s =>
            FakeServer.Answer(201, Music.MusicPlayerTests.Stream(Music.MusicPlayerTests.Session(s.Json.GetProperty("itemId").GetGuid()), 0)));
        using var music = new RabbitEars.Core.Music.MusicPlayer(rig.SignedIn, new Music.FakeAudio(), _ => Task.FromResult(new CapabilitySnapshot()));
        var vm = Assert.IsType<PlaylistViewModel>(Screens.Create(new PlaylistRoute(rig.List), rig.SignedIn));
        await vm.AppearAsync();

        await vm.PlayEntryCommand.ExecuteAsync(vm.Entries[1]);
        await music.PauseAsync();

        Assert.Equal(vm.Entries[1].Add!.ItemId, Assert.Single(rig.Server.Sent("POST", "/playback/sessions")).Json.GetProperty("itemId").GetGuid());
        Assert.Equal("Playing from Weekend", music.PlayingFrom);
    }

    private static void Watch(Microsoft.Data.Sqlite.SqliteConnection db, Guid item, long position = 0, bool watched = false, long lastPlayed = 1) =>
        db.Execute($"INSERT OR REPLACE INTO {ReplicaPeople.Stored("watch_state")} (account_id, item_id, position_ms, watched, play_count, last_played_at, changed_at) VALUES (?1, ?2, ?3, ?4, 0, ?5, 1)",
            Admin, item, position, watched, lastPlayed);

    [Fact]
    public async Task AnAlbumAndAnArtistEntryReadTheMusicRowsAndOpenTheirPages()
    {
        Guid album = default, artist = default;
        var rig = await Open("music", titles: 0, seed: (db, list, _) =>
        {
            artist = SeedTitle(db, "Ann", "artist");
            album = SeedTitle(db, "Hits", "album", parent: artist);
            SeedTitle(db, "Song 1", "song", parent: album, number: 1);
            SeedTitle(db, "Song 2", "song", parent: album, number: 2);
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, 'a0', 1), (?4, ?2, ?5, 'a1', 1)",
                Guid.CreateVersion7(), list, album, Guid.CreateVersion7(), artist);
        });
        await rig.Vm.AppearAsync();
        Assert.Equal([("Hits", "Ann · 2 songs", (Route?)new AlbumRoute(album)), ("Ann", "2 songs", new ArtistRoute(artist))],
            rig.Vm.Entries.Select(e => (e.Title, e.Detail, e.Route)));
    }

    [Fact]
    public async Task AChannelEntryPlaysItsNewestVideoInProgressElseItsNewest()
    {
        Guid channel = default;
        var videos = new Guid[3];
        var rig = await Open("youtube", titles: 0, seed: (db, list, _) =>
        {
            channel = SeedTitle(db, "Chan", "channel");
            foreach (var (n, day) in new[] { (0, 10), (1, 20), (2, 15) })
            {
                videos[n] = SeedTitle(db, $"Clip {n}", "video", parent: channel);
                db.Execute("INSERT INTO item_metadata (item_id, source, published_at) VALUES (?1, 'local', ?2)", videos[n], new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds());
            }
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, 'a0', 1)", Guid.CreateVersion7(), list, channel);
        });
        await rig.Vm.AppearAsync();
        Assert.Equal(("Chan", "3 videos", (Route?)new ChannelRoute(channel)), (rig.Vm.Entries[0].Title, rig.Vm.Entries[0].Detail, rig.Vm.Entries[0].Route));

        await rig.Vm.PlayEntryCommand.ExecuteAsync(rig.Vm.Entries[0]);
        Assert.Equal((videos[1], 2), (Played(rig.Trail).ItemId, Played(rig.Trail).Index));

        rig.Trail.Routes.Clear();
        await WriteAsync(rig.SignedIn, (db, changes) =>
        {
            Watch(db, videos[2], position: 60_000);
            changes.Add("watch_state", new RowKey([Admin, videos[2]]));
        });
        await Until(() => rig.Vm.Entries[0].WatchStep > 0);
        await rig.Vm.PlayEntryCommand.ExecuteAsync(rig.Vm.Entries[0]);
        Assert.Equal((videos[2], 1), (Played(rig.Trail).ItemId, Played(rig.Trail).Index));
    }

    [Fact]
    public async Task ACollectionEntryResumesItsMovieInProgressElseTheOneAfterTheLastWatchedElseItsFirst()
    {
        var movies = new Guid[3];
        var rig = await Open(titles: 0, seed: (db, list, _) =>
        {
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Saga')", P(70));
            for (var n = 0; n < 3; n++)
            {
                movies[n] = SeedTitle(db, $"Saga {n + 1}");
                // A collection plays in release order, which the year sets here.
                db.Execute("UPDATE item SET parsed_year = ?1 WHERE id = ?2", 2000 + n, movies[n]);
                db.Execute("INSERT INTO collection_movie (collection_id, item_id) VALUES (?1, ?2)", P(70), movies[n]);
            }
            // The last watched is the last movie: nothing comes after it, so Play starts at the first, watched or not.
            Watch(db, movies[0], watched: true, lastPlayed: 1);
            Watch(db, movies[2], watched: true, lastPlayed: 2);
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, collection_id, rank, added_at) VALUES (?1, ?2, ?3, 'a0', 1)", Guid.CreateVersion7(), list, P(70));
        });
        await rig.Vm.AppearAsync();
        Assert.Equal(("Saga", "3 movies", (Route?)new CollectionRoute(P(70))), (rig.Vm.Entries[0].Title, rig.Vm.Entries[0].Detail, rig.Vm.Entries[0].Route));

        await rig.Vm.PlayEntryCommand.ExecuteAsync(rig.Vm.Entries[0]);
        Assert.Equal(movies[0], Played(rig.Trail).ItemId);

        rig.Trail.Routes.Clear();
        await WriteAsync(rig.SignedIn, (db, changes) =>
        {
            Watch(db, movies[0], watched: true, lastPlayed: 3);
            changes.Add("watch_state", new RowKey([Admin, movies[0]]));
        });
        await rig.Vm.ReloadAsync();
        await rig.Vm.PlayEntryCommand.ExecuteAsync(rig.Vm.Entries[0]);
        Assert.Equal(movies[1], Played(rig.Trail).ItemId);
    }

    [Fact]
    public async Task AShowEntryCountsItsSeasonsSpecialsAside()
    {
        var rig = await Open(titles: 0, seed: (db, list, _) =>
        {
            var show = SeedTitle(db, "Lost", "show");
            foreach (var number in new[] { 0, 1, 2 }) db.Execute("UPDATE item SET season_number = ?2 WHERE id = ?1", SeedTitle(db, $"Season {number}", "season", parent: show), number);
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, 'a0', 1)", Guid.CreateVersion7(), list, show);
        });
        await rig.Vm.AppearAsync();
        Assert.Equal("2 seasons", Assert.Single(rig.Vm.Entries).Detail);
    }

    [Fact]
    public async Task OnlyASongEpisodeOrVideoRowShowsItsLength()
    {
        var movies = await Open(titles: 2, seed: (db, _, items) => db.Execute("UPDATE item SET kind = 'episode' WHERE id = ?1", items[1]));
        await movies.Vm.AppearAsync();
        Assert.Equal(["", "1:40:00"], movies.Vm.Entries.Select(r => r.Length));

        var youtube = await Open("youtube", titles: 0, seed: (db, list, _) =>
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, item_id, rank, added_at) VALUES (?1, ?2, ?3, 'a0', 1)", Guid.CreateVersion7(), list,
                SeedTitle(db, "Clip", "video", parent: SeedTitle(db, "Chan", "channel"))));
        await youtube.Vm.AppearAsync();
        var clip = Assert.Single(youtube.Vm.Entries);
        Assert.Equal(clip.Add!.ItemId, clip.Video);
        Assert.NotEqual("", clip.Length);
    }

    [Fact]
    public async Task ARowsMenuPlaysFromThatRowInThePlaylistAndACollectionRowHasNone()
    {
        var rig = await Open(titles: 2, seed: (db, list, _) =>
        {
            db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Set')", P(4));
            db.Execute("INSERT INTO playlist_entry (id, playlist_id, collection_id, rank, added_at) VALUES (?1, ?2, ?3, 'a9', 1)", Guid.CreateVersion7(), list, P(4));
        });
        await rig.Vm.AppearAsync();

        var menu = await ItemMenu.ReadAsync(rig.SignedIn, rig.Vm.Entries[1], rig.Vm);

        Assert.Equal(["Play", "Mark as Watched", "Favorite"], menu!.Sections[0].Select(e => e.Title));
        Assert.Null(await menu.RunAsync(menu.Sections[0][0]));
        var play = Played(rig.Trail);
        Assert.Equal((rig.Items[1], rig.List, 1), (play.ItemId, play.PlaylistId, play.Index));
        Assert.False(ItemMenu.Has(rig.Vm.Entries[2], rig.Vm));
    }

    private static Task Until(Func<bool> condition) => RabbitEars.Core.Tests.Sync.SyncKit.Until(condition);
}
