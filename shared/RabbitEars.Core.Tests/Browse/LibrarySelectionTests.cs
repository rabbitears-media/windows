using System.Text.Json;
using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Music;
using RabbitEars.Core.Tests.Session;
using RabbitEars.Core.YouTube;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Browse;

public class LibrarySelectionTests
{
    /// <summary>The set's admin, or its kid, over a replica of only what seed writes, its queue held unsent.</summary>
    private static SignedIn Seeded(Action<SqliteConnection> seed, bool kid = false)
    {
        var signedIn = R.SignIn(kid: kid, time: new ManualTime());
        R.Write(signedIn, db =>
        {
            R.Clear(db);
            db.Execute($"DELETE FROM {ReplicaPeople.Stored("watch_state")}; DELETE FROM library WHERE kind IN ('music', 'youtube');");
            MusicKit.Seed(db);
            seed(db);
        }).Wait();
        return signedIn;
    }

    private static LibrarySelection Use(SignedIn signedIn, SelectKind kind, params Guid[] shown)
    {
        var selection = new LibrarySelection(signedIn);
        selection.Use(kind, SelectionSource.Held(() => shown));
        return selection;
    }

    private static Guid[] Ids(params int[] n) => [.. n.Select(B.Id)];

    private static List<(string Operation, string Path, string? Body)> Sent(SignedIn signedIn) =>
        [.. Queued(signedIn.Sync.Replica.Folder).Select(a => (a.Operation, a.Path, a.Body))];

    [Fact]
    public void SelectIsOfferedWhereTheProfileHasAnActionAndNeverWhileSelecting()
    {
        var adult = R.SignIn();
        var kid = R.SignIn(kid: true);
        var kinds = Enum.GetValues<SelectKind>();

        Assert.All(kinds, k => Assert.True(Use(adult, k).Offers));
        Assert.Equal([SelectKind.Movie, SelectKind.Show, SelectKind.Channel, SelectKind.Video], kinds.Where(k => Use(kid, k).Offers));
        Assert.False(new LibrarySelection(adult).Offers);

        var selection = Use(adult, SelectKind.Movie);
        selection.Begin();
        Assert.False(selection.Offers);
        selection.End();
        Assert.True(selection.Offers);
    }

    [Fact]
    public void TheActionsFollowTheKindAndTheProfile()
    {
        var adult = R.SignIn();
        var kid = R.SignIn(kid: true);
        (bool Watch, bool For, bool Add) Of(SignedIn who, SelectKind kind)
        {
            var selection = Use(who, kind);
            return (selection.OffersWatch, selection.OffersFor, selection.OffersAdd);
        }

        Assert.Equal((true, true, true), Of(adult, SelectKind.Movie));
        Assert.Equal((true, true, true), Of(adult, SelectKind.Show));
        Assert.Equal((true, true, true), Of(adult, SelectKind.Channel));
        Assert.Equal((true, false, true), Of(adult, SelectKind.Video));
        Assert.Equal((false, false, true), Of(adult, SelectKind.Album));
        Assert.Equal((false, false, true), Of(adult, SelectKind.Song));
        Assert.Equal((true, false, false), Of(kid, SelectKind.Movie));
        Assert.Equal((true, false, false), Of(kid, SelectKind.Video));
    }

    [Fact]
    public void PicksAreAddedAndRemovedAndEndingClearsThem()
    {
        var selection = Use(R.SignIn(), SelectKind.Movie, Ids(1, 2, 3, 4));
        selection.Begin();
        selection.Add(Ids(2, 3));
        selection.Add(Ids(3, 4));
        Assert.Equal((3, true), (selection.Count, selection.Active));
        selection.Remove(Ids(3, 1));
        Assert.Equal(Ids(2, 4).Order(), selection.Picked.Order());
        selection.End();
        Assert.Equal((0, false), (selection.Count, selection.Active));
    }

    [Fact]
    public void BeginDoesNothingWithoutAKind()
    {
        var selection = new LibrarySelection(R.SignIn());
        selection.Begin();
        Assert.False(selection.Active);
    }

    [Fact]
    public void AnotherKindEndsSelectingAndTheSameKindKeepsIt()
    {
        var selection = Use(R.SignIn(), SelectKind.Album, Ids(1, 2));
        selection.Begin();
        selection.Add(Ids(1));

        selection.Use(SelectKind.Album, SelectionSource.Held(() => Ids(1, 2, 3)));
        Assert.Equal((true, 1), (selection.Active, selection.Count));
        selection.Use(SelectKind.Artist, SelectionSource.Held(() => Ids(1, 2)));
        Assert.Equal((false, 0), (selection.Active, selection.Count));
    }

    [Fact]
    public void WhatAddingPutsInAPlaylistIsThePicksInTheOrderTheListShowsThem()
    {
        var selection = Use(R.SignIn(), SelectKind.Show, Ids(5, 4, 3, 2, 1));
        Assert.Null(selection.Adds);
        selection.Begin();
        selection.Add(Ids(2));
        selection.Add(Ids(5));
        selection.Add(Ids(3));

        var adds = selection.Adds!;
        Assert.Equal(PlaylistKind.Tv, adds.Kind);
        Assert.Equal(Ids(5, 3, 2), adds.ItemIds);
        Assert.Equal(
            [PlaylistKind.Movies, PlaylistKind.Tv, PlaylistKind.Youtube, PlaylistKind.Youtube, PlaylistKind.Music, PlaylistKind.Music, PlaylistKind.Music],
            Enum.GetValues<SelectKind>().Select(k =>
            {
                var picked = Use(R.SignIn(), k, Ids(1));
                picked.Add(Ids(1));
                return picked.Adds!.Kind;
            }));
    }

    [Fact]
    public async Task SelectAllReadsEveryPageAndPicksTheListAndAgainClearsWhileStillSelecting()
    {
        var library = new LibraryViewModel(Seeded(db =>
        {
            for (var i = 1; i <= 130; i++) R.Movie(db, 100 + i, $"Movie {i}");
        }), new LibraryRoute(LibraryKind.Movies));
        await library.AppearAsync();
        var selection = library.Selection;
        selection.Begin();
        Assert.Equal(60, library.Items.Count);

        Assert.Null(await selection.ToggleAllAsync());

        Assert.Equal((130, 130, true, false), (library.Items.Count, selection.Count, selection.AllPicked, selection.Gathering));
        Assert.Null(await selection.ToggleAllAsync());
        Assert.Equal((0, true, false), (selection.Count, selection.Active, selection.AllPicked));
    }

    [Fact]
    public async Task SelectAllWaitsForAPageTheListIsAlreadyReadingAndReadsTheRest()
    {
        var grid = new Gated();
        await grid.AppearAsync();
        var selection = new LibrarySelection(R.SignIn());
        selection.Use(SelectKind.Movie, SelectionSource.Of(grid));
        selection.Begin();

        var scrolled = grid.LoadMoreAsync();
        var all = selection.ToggleAllAsync();
        Assert.False(all.IsCompleted);
        grid.Gate.SetResult();

        Assert.Null(await all);
        await scrolled;
        Assert.Equal((3, 3), (grid.Items.Count, selection.Count));
    }

    /// <summary>Three pages of one card each, the second and third held until the gate opens.</summary>
    private sealed class Gated : PagedViewModel
    {
        public TaskCompletionSource Gate { get; } = new();

        protected override async Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel)
        {
            if (offset > 0) await Gate.Task;
            return ([new Card(B.Id(offset + 1).ToString(), "Card", null, null, CardShape.Poster, 0, new ItemRoute(B.Id(offset + 1)))], offset < 2 ? offset + 1 : null);
        }
    }

    [Fact]
    public async Task SelectAllWithAPageThatFailsPicksNothingAndSaysWhy()
    {
        var selection = new LibrarySelection(R.SignIn());
        selection.Use(SelectKind.Movie, new SelectionSource(() => Ids(1, 2), () => false, _ => throw new HttpRequestException()));
        selection.Begin();

        Assert.Equal("The server didn’t answer. Check your connection and try again.", await selection.ToggleAllAsync());

        Assert.Equal((0, false), (selection.Count, selection.Gathering));
    }

    [Fact]
    public async Task EndingWhileSelectAllReadsStopsTheReadingAndPicksNothing()
    {
        var selection = new LibrarySelection(R.SignIn());
        selection.Use(SelectKind.Movie, new SelectionSource(() => Ids(1, 2), () => true, cancel => Task.Delay(Timeout.Infinite, cancel)));
        selection.Begin();

        var reading = selection.ToggleAllAsync();
        Assert.True(selection.Gathering);
        selection.End();

        Assert.Null(await reading);
        Assert.Equal((false, 0, false), (selection.Gathering, selection.Count, selection.Active));
    }

    [Fact]
    public async Task MarkingShowsWatchedQueuesEachEpisodeInOneActionAndEndsSelecting()
    {
        var signedIn = Seeded(db =>
        {
            R.Show(db, 20, "Severance");
            R.Season(db, 21, 20, 1, 22, 23);
            R.Show(db, 30, "Andor");
            R.Season(db, 31, 30, 1, 32);
        });
        var library = new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Tv));
        await library.AppearAsync();
        library.Selection.Begin();
        library.Selection.Add(Ids(20, 30));

        Assert.Null(await library.Selection.MarkWatchedAsync(true));

        var (operation, path, body) = Assert.Single(Sent(signedIn));
        Assert.Equal(("putWatchStates", $"/profiles/{Admin}/watch-state/batch"), (operation, path));
        using var json = JsonDocument.Parse(body!);
        Assert.Equal(Ids(32, 22, 23).Order(), json.RootElement.GetProperty("itemIds").EnumerateArray().Select(e => e.GetGuid()).Order());
        Assert.True(json.RootElement.GetProperty("watched").GetBoolean());
        Assert.Equal((false, 0), (library.Selection.Active, library.Selection.Count));
    }

    [Fact]
    public async Task MarkingForQueuesOneAudienceEachInListOrderAndSetsTheMark()
    {
        var signedIn = Seeded(db =>
        {
            R.Movie(db, 10, "One");
            R.Movie(db, 11, "Two");
            R.Movie(db, 12, "Three");
        });
        var library = new LibraryViewModel(signedIn, new LibraryRoute(LibraryKind.Movies));
        await library.AppearAsync();
        library.Selection.Begin();
        library.Selection.Add(Ids(10, 12));

        Assert.Null(await library.Selection.MarkForAsync(Audience.Kids));

        Assert.Equal([$"setAudience /items/{B.Id(12)}/audience", $"setAudience /items/{B.Id(10)}/audience"], Sent(signedIn).Select(a => $"{a.Operation} {a.Path}"));
        var marks = await signedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT audience FROM item WHERE id IN (?1, ?2, ?3) ORDER BY id", r => r.GetString(0), B.Id(10), B.Id(11), B.Id(12)));
        Assert.Equal(["kids", "adults", "kids"], marks);
        Assert.False(library.Selection.Active);
    }

    [Fact]
    public async Task AMarkTheReplicaRefusesSaysWhyQueuesNothingAndKeepsTheSelection()
    {
        var signedIn = Seeded(db => R.Movie(db, 10, "One"));
        var gone = B.Id(99);
        var selection = new LibrarySelection(signedIn);
        selection.Use(SelectKind.Movie, SelectionSource.Held(() => [gone, B.Id(10)]));
        selection.Begin();
        selection.Add([gone, B.Id(10)]);

        Assert.Equal("That title is no longer available.", await selection.MarkWatchedAsync(true));

        Assert.Empty(Sent(signedIn));
        Assert.Equal((true, 2), (selection.Active, selection.Count));
    }

    [Fact]
    public async Task MarkingWithNothingPickedDoesNothing()
    {
        var signedIn = Seeded(db => R.Movie(db, 10, "One"));
        var selection = Use(signedIn, SelectKind.Movie, B.Id(10));
        selection.Begin();

        Assert.Null(await selection.MarkWatchedAsync(true));

        Assert.Empty(Sent(signedIn));
        Assert.True(selection.Active);
    }

    [Fact]
    public async Task MusicSelectsItsTabsKindAndSelectAllReadsTheTabsWholeList()
    {
        var rig = new MusicRig();
        await rig.SeedAsync();
        var music = new MusicViewModel(rig.SignedIn, new MusicRoute(), rig.Player);
        await music.AppearAsync();
        music.Selection.Begin();
        music.Selection.Add([MusicRig.Id(1)]);

        music.Tab = MusicTab.Songs;
        Assert.Equal((false, 0), (music.Selection.Active, music.Selection.Count));
        await B.Until(() => music.Songs.Items.Count == 6);
        music.Selection.Begin();
        Assert.Null(await music.Selection.ToggleAllAsync());

        Assert.Equal(music.Songs.Items.Select(r => r.Id).Order(), music.Selection.Picked.Order());
        Assert.Equal(PlaylistKind.Music, music.Selection.Adds!.Kind);
    }

    [Fact]
    public async Task YouTubeChannelsMarkEachOfTheirVideosWatchedAndVideosSelectAcrossPages()
    {
        var signedIn = Seeded(_ => { });
        var youtube = new YouTubeViewModel(signedIn, new YouTubeRoute());
        await youtube.AppearAsync();
        Assert.Null(await ToggleAll(youtube));
        Assert.Equal(5, youtube.Selection.Count);
        Assert.Equal(PlaylistKind.Youtube, youtube.Selection.Adds!.Kind);

        youtube.Tab = YouTubeTab.Channels;
        await B.Until(() => youtube.Channels.Count == 2);
        Assert.Equal((false, 0), (youtube.Selection.Active, youtube.Selection.Count));
        youtube.Selection.Begin();
        Assert.Null(await ToggleAll(youtube));
        Assert.Equal(2, youtube.Selection.Count);

        Assert.Null(await youtube.Selection.MarkWatchedAsync(true));

        var (operation, _, body) = Assert.Single(Sent(signedIn));
        Assert.Equal("putWatchStates", operation);
        using var json = JsonDocument.Parse(body!);
        Assert.Equal(new[] { 71, 72, 73, 74, 75 }.Select(MusicRig.Id).Order(), json.RootElement.GetProperty("itemIds").EnumerateArray().Select(e => e.GetGuid()).Order());
    }

    private static Task<string?> ToggleAll(YouTubeViewModel youtube)
    {
        youtube.Selection.Begin();
        return youtube.Selection.ToggleAllAsync();
    }
}
