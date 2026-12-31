using RabbitEars.Api.Models;
using RabbitEars.Core.Tests.Music;
using RabbitEars.Core.YouTube;
using static RabbitEars.Core.Tests.YouTube.YouTubeJson;

namespace RabbitEars.Core.Tests.YouTube;

public class ChannelAndVideoTests
{
    private static readonly Guid ChannelId = MusicRig.Id(600);

    /// <summary>A channel whose video 3 is in progress, its videos read two to a page.</summary>
    private static MusicRig ChannelRig(bool inProgress = true)
    {
        var rig = Rig();
        rig.Server.Json("GET", "/youtube/channels/{id}", Channel(600, "Veritasium"));
        rig.Server.On("GET", "/youtube/videos", s => FakeServer.Answer(200,
            s.Query.Contains("inProgress=true", StringComparison.Ordinal) ? (inProgress ? Page(Video(3, "Half seen", positionMs: 60_000)) : Page())
            : s.Query.Contains("limit=1&", StringComparison.Ordinal) || s.Query.EndsWith("limit=1", StringComparison.Ordinal) ? Page(Video(1, "Newest"))
            : s.Query.Contains("offset=2", StringComparison.Ordinal) ? Page([Video(3, "Half seen", positionMs: 60_000), Video(4, "Gone", unavailable: true)])
            : Page([Video(1, "Newest"), Video(2, "Older")], 2)));
        rig.Server.On("PUT", $"/profiles/{MusicRig.Profile}/youtube/channels/{{id}}/watch-state", _ => FakeServer.Answer(204));
        return rig;
    }

    [Fact]
    public async Task AChannelResumesTheVideoInProgressAndListsItsVideosWithoutItsName()
    {
        var rig = ChannelRig();
        var vm = new ChannelViewModel(rig.SignedIn, new ChannelRoute(ChannelId));

        await vm.AppearAsync();

        Assert.Equal("Veritasium", vm.Title);
        Assert.Equal("212 videos · 3 unwatched · Last video yesterday", vm.Line);
        Assert.Equal("Resume", vm.PlayLabel);
        Assert.True(vm.CanPlay);
        Assert.Equal(MusicRig.Id(3), vm.PlayItemId);
        Assert.Equal("Mark as Watched", vm.WatchLabel);
        Assert.Equal(["Newest", "Older"], vm.Videos.Items.Select(c => c.Title));
        Assert.Equal("12m 5s · 3 days ago", vm.Videos.Items[0].Subtitle);
        Assert.Contains($"channelId={ChannelId}", rig.Server.Sent("GET", "/youtube/videos")[^1].Query, StringComparison.Ordinal);
        Assert.Equal(["Newest", "Oldest", "Title", "Length", "Recently played"], vm.VideoSort.Options.Select(o => o.Title));

        vm.PlayCommand.Execute(null);
        Assert.Equal(new PlayerRoute(new PlayRequest(MusicRig.Id(3))), Assert.Single(rig.Routes));
    }

    [Fact]
    public async Task WithNothingInProgressPlayStartsTheNewest()
    {
        var rig = ChannelRig(inProgress: false);
        var vm = new ChannelViewModel(rig.SignedIn, new ChannelRoute(ChannelId));
        await vm.AppearAsync();
        Assert.Equal("Play", vm.PlayLabel);
        Assert.Equal(MusicRig.Id(1), vm.PlayItemId);
        vm.PlayCommand.Execute(null);
        Assert.Equal(new PlayerRoute(new PlayRequest(MusicRig.Id(1))), Assert.Single(rig.Routes));
    }

    [Fact]
    public async Task ShuffleQueuesEveryVideoWithAFileOnceEachFromItsStart()
    {
        var rig = ChannelRig();
        var vm = new ChannelViewModel(rig.SignedIn, new ChannelRoute(ChannelId));
        await vm.AppearAsync();

        await vm.ShuffleCommand.ExecuteAsync(null);

        var request = Assert.IsType<PlayerRoute>(Assert.Single(rig.Routes)).Request;
        Assert.Equal(0, request.PositionMs);
        Assert.Equal([MusicRig.Id(1), MusicRig.Id(2), MusicRig.Id(3)], new[] { request.ItemId }.Concat(request.Queue!).Order());
    }

    [Fact]
    public async Task MarkingTheChannelWatchedReloadsItOnceAndItsVideosEchoesPass()
    {
        var rig = ChannelRig();
        var vm = new ChannelViewModel(rig.SignedIn, new ChannelRoute(ChannelId));
        await vm.AppearAsync();

        await vm.ToggleWatchedCommand.ExecuteAsync(null);

        Assert.Equal("""{"watched":true}""", Assert.Single(rig.Server.Sent("PUT", $"/profiles/{MusicRig.Profile}/youtube/channels/{{id}}/watch-state")).Body);
        Assert.Equal(2, rig.Server.Sent("GET", "/youtube/channels/{id}").Count);
        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = MusicRig.Id(2) });
        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = MusicRig.Id(3) });
        Assert.Equal(2, rig.Server.Sent("GET", "/youtube/channels/{id}").Count);
        Assert.Null(vm.Alert);
    }

    [Fact]
    public async Task AWatchChangeToOneOfItsVideosReloadsItAndAFailedMarkSaysWhy()
    {
        var rig = ChannelRig();
        rig.Server.On("PUT", $"/profiles/{MusicRig.Profile}/youtube/channels/{{id}}/watch-state", _ => FakeServer.Answer(503));
        var vm = new ChannelViewModel(rig.SignedIn, new ChannelRoute(ChannelId));
        await vm.AppearAsync();

        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = MusicRig.Id(77) });
        Assert.Single(rig.Server.Sent("GET", "/youtube/channels/{id}"));
        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = MusicRig.Id(2) });
        await YouTubeViewModelTests.Until(() => rig.Server.Sent("GET", "/youtube/channels/{id}").Count == 2);

        await vm.ToggleWatchedCommand.ExecuteAsync(null);
        Assert.Equal("The server answered 503.", vm.Alert);
    }

    [Fact]
    public async Task AVideoShowsItsNeighborsAndMoreFromItsChannel()
    {
        var rig = Rig();
        rig.Server.Json("GET", "/youtube/videos/{id}", Video(1, "Why boats float", positionMs: 30_000));
        rig.Server.Json("GET", "/youtube/videos/{id}/related", $$"""{"next":{{Video(2, "Next one")}},"previous":null}""");
        rig.Server.Json("GET", "/youtube/videos", Page([.. Enumerable.Range(1, 13).Select(n => Video(n, $"V{n}"))]));
        rig.Server.On("PUT", $"/profiles/{MusicRig.Profile}/watch-state/{{id}}", _ => FakeServer.Answer(200, """{"watched":true,"positionMs":0}"""));
        var vm = new VideoViewModel(rig.SignedIn, MusicRig.Id(1));

        await vm.AppearAsync();

        Assert.Equal("Why boats float", vm.Title);
        Assert.Equal("12m 5s · 3 days ago", vm.Line);
        Assert.Equal("Veritasium", vm.ChannelTitle);
        Assert.Equal("1080p", vm.Quality);
        Assert.Equal("Resume", vm.PlayLabel);
        Assert.Equal("Next one", vm.Next?.Title);
        Assert.Null(vm.Previous);
        Assert.Equal("More from Veritasium", vm.MoreTitle);
        Assert.Equal(12, vm.MoreFromChannel.Count);
        Assert.DoesNotContain(vm.MoreFromChannel, c => c.Title == "V1");
        Assert.Contains("limit=13", rig.Server.Sent("GET", "/youtube/videos")[0].Query, StringComparison.Ordinal);

        vm.PlayCommand.Execute(null);
        vm.OpenChannelCommand.Execute(null);
        Assert.Equal([new PlayerRoute(new PlayRequest(MusicRig.Id(1))), new ChannelRoute(ChannelId)], rig.Routes);

        await vm.ToggleWatchedCommand.ExecuteAsync(null);
        Assert.True(Assert.Single(rig.Server.Sent("PUT", $"/profiles/{MusicRig.Profile}/watch-state/{{id}}")).Json.GetProperty("watched").GetBoolean());
        Assert.Equal(2, rig.Server.Sent("GET", "/youtube/videos/{id}").Count);
        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = MusicRig.Id(1) });
        Assert.Equal(2, rig.Server.Sent("GET", "/youtube/videos/{id}").Count);

        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = MusicRig.Id(50) });
        Assert.Equal(2, rig.Server.Sent("GET", "/youtube/videos/{id}").Count);
        rig.SignedIn.Live.Dispatch(new Event { Kind = EventKind.Watch_state, ItemId = MusicRig.Id(2) });
        await YouTubeViewModelTests.Until(() => rig.Server.Sent("GET", "/youtube/videos/{id}").Count == 3);
    }
}
