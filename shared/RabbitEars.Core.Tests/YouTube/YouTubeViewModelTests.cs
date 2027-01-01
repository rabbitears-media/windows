using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Music;
using RabbitEars.Core.YouTube;
using static RabbitEars.Core.Tests.Music.MusicRig;

namespace RabbitEars.Core.Tests.YouTube;

public class YouTubeViewModelTests
{
    [Fact]
    public async Task VideosListNewestFirstFromTheReplicaAndTheCountIsEveryChannelsVideos()
    {
        var (rig, _) = await YouTubeKit.Rig();
        await rig.Write(db => MusicKit.Played(db, 71, position: 300_000), "watch_state", Profile, Id(71));
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute());

        await vm.AppearAsync();

        Assert.Equal(["Pi", "Why boats float", "Older", "Half seen", "Gone"], vm.Videos.Items.Select(c => c.Title));
        var card = vm.Videos.Items[1];
        Assert.Equal(("12m 5s · 3 days ago · Veritasium", "/api/v2/artwork/local/601.jpg", CardShape.Landscape, new VideoRoute(Id(71))),
            (card.Subtitle, card.Artwork, card.Shape, card.Route));
        Assert.InRange(card.WatchStep, 1, 99);
        Assert.Equal("5 videos", vm.Caption);
        Assert.Equal(["Any channel", "3Blue1Brown", "Veritasium"], vm.Filters.Choices.Select(c => c.Name));
        Assert.True(vm.Filters.OffersUnwatched);
        Assert.True(vm.Filters.OffersFavorites);
        Assert.Equal(["Newest", "Title", "Channel", "Length", "Recently played"], vm.Sort.Options.Select(o => o.Title));
        Assert.DoesNotContain(rig.Server.Requests, r => r.Path.StartsWith("/youtube", StringComparison.Ordinal));

        vm.OpenCommand.Execute(card);
        Assert.Equal(new VideoRoute(Id(71)), Assert.Single(rig.Routes));
    }

    [Fact]
    public async Task FiltersNarrowTheVideosAndTheCaptionCountsThemOfEveryVideo()
    {
        var (rig, _) = await YouTubeKit.Rig();
        await rig.Write(db =>
        {
            MusicKit.Played(db, 72, watched: true, plays: 1);
            db.Execute("INSERT INTO favorite VALUES (?1, ?2, 1)", Profile, Id(73));
        }, "watch_state", Profile, Id(72));
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute());
        await vm.AppearAsync();

        vm.Filters.Unwatched = true;
        await Until(() => vm.Caption == "4 of 5 videos");
        Assert.DoesNotContain(vm.Videos.Items, c => c.Title == "Older");
        vm.Filters.Picked = vm.Filters.Choices[2];
        await Until(() => vm.Videos.Items.Count == 3);
        Assert.Equal("Channel: Veritasium", vm.Filters.PickLabel);
        Assert.Equal("Filter (2)", vm.Filters.Label);
        vm.Filters.Favorites = true;
        await Until(() => vm.Videos.Items.Count == 1);
        Assert.Equal(["Half seen"], vm.Videos.Items.Select(c => c.Title));
        Assert.Equal("1 of 5 videos", vm.Caption);

        vm.Filters.ClearCommand.Execute(null);
        await Until(() => vm.Videos.Items.Count == 5);
        Assert.Equal("5 videos", vm.Caption);
    }

    [Fact]
    public async Task AnEmptyVideosListSaysNoVideosMatchAndKeepsTheCount()
    {
        var (rig, _) = await YouTubeKit.Rig();
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute());
        await vm.AppearAsync();
        Assert.Equal("", vm.EmptyText);

        vm.Filters.Favorites = true;

        await Until(() => vm.Videos.Items.Count == 0 && vm.EmptyText.Length > 0);
        Assert.Equal(("No videos match.", "0 of 5 videos"), (vm.EmptyText, vm.CountText));
        vm.Tab = YouTubeTab.Channels;
        await Until(() => vm.EmptyText == "");
    }

    [Fact]
    public async Task ChannelsListEveryChannelAndUnwatchedNarrowsThemWithoutReadingAgain()
    {
        var (rig, _) = await YouTubeKit.Rig();
        await rig.Write(db => MusicKit.Played(db, 75, watched: true, plays: 1), "watch_state", Profile, Id(75));
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute()) { Tab = YouTubeTab.Channels };
        await vm.AppearAsync();
        var veritasium = vm.Channels[1];
        Assert.Equal(("Veritasium", "4 videos", "/api/v2/artwork/local/601.jpg", CardShape.Circle, new ChannelRoute(Id(601))),
            (veritasium.Title, veritasium.Subtitle, veritasium.Artwork, veritasium.Shape, veritasium.Route));
        Assert.Equal(100, vm.Channels[0].WatchStep);
        Assert.Equal("2 channels", vm.Caption);
        Assert.Equal(["Title", "Latest video"], vm.Sort.Options.Select(o => o.Title));
        Assert.False(vm.Filters.OffersPick);

        vm.Filters.Unwatched = true;
        Assert.Equal(["Veritasium"], vm.Channels.Select(c => c.Title));
        Assert.Equal("1 of 2 channels", vm.Caption);

        vm.Filters.ClearCommand.Execute(null);
        vm.Sort.Choose(vm.Sort.Options[1]);
        await Until(() => vm.Channels[0].Title == "3Blue1Brown");
        vm.Sort.Choose(vm.Sort.Options[1]);
        await Until(() => vm.Channels[0].Title == "Veritasium");
        Assert.Equal(YouTubeTab.Channels, new YouTubeViewModel(rig.SignedIn, new YouTubeRoute()).Tab);
    }

    [Fact]
    public async Task AWatchChangeReloadsAListOnlyForAVideoItListsAndAnAggregateOneOncePerMinute()
    {
        var (rig, time) = await YouTubeKit.Rig();
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute());
        await vm.AppearAsync();

        // The title changes quietly, as only a reload shows.
        await rig.Write(db => db.Execute("UPDATE item SET parsed_title = 'Renamed' WHERE id = ?1", Id(71)), "watch_state", Profile, Id(99));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Contains(vm.Videos.Items, c => c.Title == "Why boats float");
        await rig.Write(db => MusicKit.Played(db, 71, position: 5), "watch_state", Profile, Id(71));
        await Until(() => vm.Videos.Items.Any(c => c.Title == "Renamed"));

        vm.Tab = YouTubeTab.Channels;
        await Task.Delay(200, TestContext.Current.CancellationToken);
        await rig.Write(db => db.Execute("UPDATE item SET parsed_title = 'Renamed Channel' WHERE id = ?1", Id(601)), "watch_state", Profile, Id(99));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(vm.Channels, c => c.Title == "Renamed Channel");
        time.Advance(TimeSpan.FromSeconds(60));
        await Until(() => vm.Channels.Any(c => c.Title == "Renamed Channel"));
    }

    [Fact]
    public async Task RecentlyPlayedReversedListsTheLeastRecentFirst()
    {
        var (rig, _) = await YouTubeKit.Rig();
        await rig.Write(db =>
        {
            MusicKit.Played(db, 72, plays: 1, lastPlayed: 2000);
            MusicKit.Played(db, 73, plays: 1, lastPlayed: 1000);
        }, "watch_state", Profile, Id(72));
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute());
        await vm.AppearAsync();
        vm.Sort.Choose(vm.Sort.Options[4]);
        await Until(() => vm.Videos.Items[0].Title == "Older");
        vm.Sort.Choose(vm.Sort.Options[4]);
        await Until(() => vm.Videos.Items[0].Title == "Half seen");
        Assert.True(vm.Sort.Reversed);
    }

    [Fact]
    public async Task OfflineTheVideosStillShowFromTheReplica()
    {
        var (rig, _) = await YouTubeKit.Rig();
        rig.Server.On("GET", "/youtube/videos", _ => FakeServer.Answer(503));
        rig.Server.On("GET", "/youtube/channels", _ => FakeServer.Answer(503));
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute());
        await vm.AppearAsync();
        Assert.Null(vm.Error);
        Assert.Equal(5, vm.Videos.Items.Count);
    }

    [Fact]
    public void EachYouTubeRouteHasItsScreen()
    {
        var rig = new MusicRig();
        Assert.IsType<YouTubeViewModel>(Screens.Create(new YouTubeRoute(), rig.SignedIn));
        Assert.IsType<ChannelViewModel>(Screens.Create(new ChannelRoute(Id(600)), rig.SignedIn));
    }

    internal static Task Until(Func<bool> done) => MusicPlayerTests.Until(done);
}
