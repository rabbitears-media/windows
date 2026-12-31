using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Tests.Music;
using RabbitEars.Core.YouTube;
using static RabbitEars.Core.Tests.YouTube.YouTubeJson;

namespace RabbitEars.Core.Tests.YouTube;

public class YouTubeViewModelTests
{
    private static MusicRig WithChannels(params string[] features)
    {
        var rig = Rig(features);
        rig.Server.Json("GET", "/youtube/channels", Page(Channel(601, "Veritasium", videos: 200, unwatched: 0, step: 100), Channel(600, "3Blue1Brown", videos: 15)));
        return rig;
    }

    [Fact]
    public async Task VideosListNewestFirstAndTheCountIsEveryChannelsVideos()
    {
        var rig = WithChannels(ServerFeatures.FavoritesFilter);
        rig.Server.Json("GET", "/youtube/videos", Page(Video(1, "Why boats float", step: 45)));
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute());

        await vm.AppearAsync();

        var card = Assert.Single(vm.Videos.Items);
        Assert.Equal(new Card(MusicRig.Id(1).ToString(), "Why boats float", "12m 5s · 3 days ago · Veritasium", "/api/v2/artwork/poster/1", CardShape.Landscape, 45,
            new PlayerRoute(new PlayRequest(MusicRig.Id(1)))), card);
        Assert.Contains("sort=newest", rig.Server.Sent("GET", "/youtube/videos")[0].Query, StringComparison.Ordinal);
        Assert.Equal("215 videos", vm.Caption);
        Assert.Equal(["Any channel", "3Blue1Brown", "Veritasium"], vm.Filters.Choices.Select(c => c.Name));
        Assert.True(vm.Filters.OffersUnwatched);
        Assert.True(vm.Filters.OffersFavorites);
        Assert.Equal(["Newest", "Title", "Channel", "Length", "Recently played"], vm.Sort.Options.Select(o => o.Title));

        vm.OpenCommand.Execute(card);
        Assert.Equal(new PlayerRoute(new PlayRequest(MusicRig.Id(1))), Assert.Single(rig.Routes));
    }

    [Fact]
    public async Task FiltersNarrowTheVideosAndTheCountSaysMoreAreToCome()
    {
        var rig = WithChannels();
        rig.Server.On("GET", "/youtube/videos", s => FakeServer.Answer(200, Page([Video(1, "Why boats float")], s.Query.Contains("unwatched", StringComparison.Ordinal) ? 200 : null)));
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute());
        await vm.AppearAsync();

        vm.Filters.Unwatched = true;
        await Until(() => vm.Caption == "1+ of 215 videos");
        vm.Filters.Picked = vm.Filters.Choices[1];
        await Until(() => rig.Server.Sent("GET", "/youtube/videos").Any(s => s.Query.Contains($"channelId={MusicRig.Id(600)}", StringComparison.Ordinal)));
        Assert.Contains("unwatched=true", rig.Server.Sent("GET", "/youtube/videos")[^1].Query, StringComparison.Ordinal);
        Assert.Equal("Channel: 3Blue1Brown", vm.Filters.PickLabel);
        Assert.False(vm.Filters.OffersFavorites);
    }

    [Fact]
    public async Task ChannelsListEveryChannelAndUnwatchedNarrowsThemWithoutAsking()
    {
        var rig = WithChannels(ServerFeatures.ListOrder);
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute()) { Tab = YouTubeTab.Channels };
        await vm.AppearAsync();
        Assert.Empty(rig.Server.Sent("GET", "/youtube/videos"));
        Assert.Equal(new Card(MusicRig.Id(601).ToString(), "Veritasium", "200 videos", "/api/v2/artwork/poster/601", CardShape.Circle, 100, new ChannelRoute(MusicRig.Id(601))), vm.Channels[0]);
        Assert.Equal(80, vm.Channels[1].WatchStep);
        Assert.Equal("2 channels", vm.Caption);
        Assert.Equal(["Title", "Latest video"], vm.Sort.Options.Select(o => o.Title));
        Assert.False(vm.Filters.OffersPick);

        vm.Filters.Unwatched = true;
        Assert.Equal(["3Blue1Brown"], vm.Channels.Select(c => c.Title));
        Assert.Equal("1 of 2 channels", vm.Caption);
        Assert.Single(rig.Server.Sent("GET", "/youtube/channels"));

        vm.Sort.Choose(vm.Sort.Options[1]);
        await Until(() => rig.Server.Sent("GET", "/youtube/channels").Count == 2);
        Assert.Contains("sort=latest", rig.Server.Sent("GET", "/youtube/channels")[1].Query, StringComparison.Ordinal);
        Assert.Equal(YouTubeTab.Channels, new YouTubeViewModel(rig.SignedIn, new YouTubeRoute()).Tab);
    }

    [Fact]
    public async Task AWatchChangeReloadsOnlyWhatItMoves()
    {
        var rig = WithChannels();
        rig.Server.Json("GET", "/youtube/videos", Page(Video(1, "Why boats float")));
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute());
        await vm.AppearAsync();

        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = MusicRig.Id(99) });
        Assert.Single(rig.Server.Sent("GET", "/youtube/videos"));
        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = MusicRig.Id(1) });
        await Until(() => rig.Server.Sent("GET", "/youtube/videos").Count == 2);

        vm.Tab = YouTubeTab.Channels;
        await Until(() => rig.Server.Sent("GET", "/youtube/channels").Count == 3);
        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = MusicRig.Id(99) });
        await Until(() => rig.Server.Sent("GET", "/youtube/channels").Count == 4);
    }

    [Fact]
    public async Task RecentlyPlayedReversedAsksLeastRecentFirst()
    {
        var rig = WithChannels(ServerFeatures.ListOrder);
        rig.Server.Json("GET", "/youtube/videos", Page(Video(1, "Why boats float")));
        var vm = new YouTubeViewModel(rig.SignedIn, new YouTubeRoute());
        await vm.AppearAsync();
        vm.Sort.Choose(vm.Sort.Options[4]);
        vm.Sort.Choose(vm.Sort.Options[4]);
        await Until(() => rig.Server.Sent("GET", "/youtube/videos").Any(s => s.Query.Contains("order=asc", StringComparison.Ordinal)));
        Assert.Contains("sort=played", rig.Server.Sent("GET", "/youtube/videos")[^1].Query, StringComparison.Ordinal);
    }

    [Fact]
    public void EachYouTubeRouteHasItsScreen()
    {
        var rig = Rig();
        Assert.IsType<YouTubeViewModel>(Screens.Create(new YouTubeRoute(), rig.SignedIn));
        Assert.IsType<ChannelViewModel>(Screens.Create(new ChannelRoute(MusicRig.Id(600)), rig.SignedIn));
    }

    internal static Task Until(Func<bool> done) => MusicPlayerTests.Until(done);
}
