using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Music;
using RabbitEars.Core.YouTube;
using static RabbitEars.Core.Tests.Music.MusicRig;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.YouTube;

public class ChannelAndVideoTests
{
    private static readonly Guid ChannelId = Id(601);

    /// <summary>Veritasium, whose video 3 is in progress.</summary>
    private static async Task<(MusicRig Rig, Tests.Session.ManualTime Time)> ChannelRig(bool inProgress = true)
    {
        var made = await YouTubeKit.Rig();
        if (inProgress) await made.Rig.Write(db => MusicKit.Played(db, 73, position: 60_000), "watch_state", Profile, Id(73));
        return made;
    }

    [Fact]
    public async Task AChannelResumesTheVideoInProgressAndListsItsVideosWithoutItsName()
    {
        var (rig, _) = await ChannelRig();
        var vm = new ChannelViewModel(rig.SignedIn, new ChannelRoute(ChannelId));

        await vm.AppearAsync();

        Assert.Equal("Veritasium", vm.Title);
        Assert.Equal("4 videos · 4 unwatched · Last video 3 days ago", vm.Line);
        Assert.Equal(["4 videos", "4 unwatched", "Last video 3 days ago"], vm.Facts);
        Assert.True(vm.CanShuffle);
        Assert.Equal("Resume", vm.PlayLabel);
        Assert.True(vm.CanPlay);
        Assert.Equal(Id(73), vm.PlayItemId);
        Assert.Equal("Mark as Watched", vm.WatchLabel);
        Assert.Equal(["Why boats float", "Older", "Half seen", "Gone"], vm.Videos.Items.Select(c => c.Title));
        Assert.Equal("12m 5s · 3 days ago", vm.Videos.Items[0].Subtitle);
        Assert.Equal(["Newest", "Oldest", "Title", "Channel", "Length", "Recently played"], vm.VideoSort.Options.Select(o => o.Title));
        Assert.DoesNotContain(rig.Server.Requests, r => r.Path.StartsWith("/youtube", StringComparison.Ordinal));

        vm.PlayCommand.Execute(null);
        Assert.Equal(new PlayerRoute(new PlayRequest(Id(73))), Assert.Single(rig.Routes));
    }

    [Fact]
    public async Task AWatchedVideoWithAResumePositionStillStartsThePlayAndWithNoneTheNewest()
    {
        var (rig, _) = await ChannelRig(inProgress: false);
        var vm = new ChannelViewModel(rig.SignedIn, new ChannelRoute(ChannelId));
        await vm.AppearAsync();
        Assert.Equal(("Play", Id(71)), (vm.PlayLabel, vm.PlayItemId));

        await rig.Write(db => MusicKit.Played(db, 72, position: 9_000, watched: true, plays: 1), "watch_state", Profile, Id(72));
        await Until(() => vm.PlayItemId == Id(72));
        Assert.Equal("Resume", vm.PlayLabel);
    }

    [Fact]
    public async Task ShuffleQueuesEveryAvailableVideoOnceEachFromItsStart()
    {
        var (rig, _) = await ChannelRig();
        var vm = new ChannelViewModel(rig.SignedIn, new ChannelRoute(ChannelId));
        await vm.AppearAsync();

        await vm.ShuffleCommand.ExecuteAsync(null);

        var request = Assert.IsType<PlayerRoute>(Assert.Single(rig.Routes)).Request;
        Assert.Equal(0, request.PositionMs);
        Assert.Equal([Id(71), Id(72), Id(73)], new[] { request.ItemId }.Concat(request.Queue!).Order());
    }

    [Fact]
    public async Task MarkingTheChannelWatchedAppliesAtOnceAndQueuesOneRequestTouchingEveryVideo()
    {
        var (rig, _) = await ChannelRig();
        var vm = new ChannelViewModel(rig.SignedIn, new ChannelRoute(ChannelId));
        await vm.AppearAsync();

        await vm.ToggleWatchedCommand.ExecuteAsync(null);

        Assert.Null(vm.Alert);
        await Until(() => vm.WatchLabel == "Mark as Unwatched");
        Assert.Equal("Mark as Unwatched", vm.WatchLabel);
        var (operation, method, path, body) = Assert.Single(Queued(rig.SignedIn.Sync.Replica.Folder));
        Assert.Equal(("putYouTubeChannelWatchState", "PUT", $"/profiles/{Profile}/youtube/channels/{ChannelId}/watch-state"), (operation, method, path));
        Assert.True(JsonDocument.Parse(body!).RootElement.GetProperty("watched").GetBoolean());
        Assert.Equal(4, await rig.SignedIn.Sync.Replica.ReadAsync(db => db.Long("SELECT COUNT(*) FROM watch_state WHERE account_id = ?1 AND watched = 1 AND item_id IN (SELECT id FROM item WHERE parent_id = ?2)", Profile, ChannelId)));
        Assert.Null(vm.Alert);
    }

    [Fact]
    public async Task AWatchChangeToOneOfItsVideosReloadsItAndAnotherChannelsDoesNot()
    {
        var (rig, _) = await ChannelRig();
        var vm = new ChannelViewModel(rig.SignedIn, new ChannelRoute(ChannelId));
        await vm.AppearAsync();

        await rig.Write(db => db.Execute("UPDATE item SET parsed_title = 'Renamed' WHERE id = ?1", Id(601)), "watch_state", Profile, Id(75));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal("Veritasium", vm.Title);
        await rig.Write(db => MusicKit.Played(db, 72, watched: true, plays: 1), "watch_state", Profile, Id(72));
        await Until(() => vm.Title == "Renamed");
    }

    [Fact]
    public async Task AVideoShowsItsNeighborsAndMoreFromItsChannelAndTogglesWatchedThroughTheQueue()
    {
        var (rig, _) = await YouTubeKit.Rig();
        await rig.Write(db => MusicKit.Played(db, 72, position: 30_000), "watch_state", Profile, Id(72));
        var vm = new VideoViewModel(rig.SignedIn, Id(72));

        await vm.AppearAsync();

        Assert.Equal("Older", vm.Title);
        Assert.Equal("12m 5s · last week", vm.Line);
        Assert.Equal("12m 5s · last week · 12m left", vm.Facts);
        Assert.Equal("Veritasium", vm.ChannelTitle);
        Assert.Equal("1080p", vm.Quality);
        Assert.Equal("Resume", vm.PlayLabel);
        Assert.Equal("Why boats float", vm.Next?.Title);
        Assert.Equal("Half seen", vm.Previous?.Title);
        Assert.Equal("More from Veritasium", vm.MoreTitle);
        Assert.Equal(["Why boats float", "Half seen", "Gone"], vm.MoreFromChannel.Select(c => c.Title));

        vm.PlayCommand.Execute(null);
        vm.OpenChannelCommand.Execute(null);
        Assert.Equal([new PlayerRoute(new PlayRequest(Id(72))), new ChannelRoute(ChannelId)], rig.Routes);

        await vm.ToggleWatchedCommand.ExecuteAsync(null);
        await Until(() => vm.PlayLabel == "Play");
        var (operation, method, path, body) = Assert.Single(Queued(rig.SignedIn.Sync.Replica.Folder));
        Assert.Equal(("putWatchState", "PUT", $"/profiles/{Profile}/watch-state/{Id(72)}"), (operation, method, path));
        Assert.True(JsonDocument.Parse(body!).RootElement.GetProperty("watched").GetBoolean());
        Assert.DoesNotContain(rig.Server.Requests, r => r.Path.StartsWith("/youtube", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AChannelAndAVideoStarThroughTheQueueAndTheReplicaFlipsTheirLabels()
    {
        var (rig, _) = await ChannelRig();
        var channel = new ChannelViewModel(rig.SignedIn, new ChannelRoute(ChannelId));
        var video = new VideoViewModel(rig.SignedIn, Id(72));
        await channel.AppearAsync();
        await video.AppearAsync();
        Assert.Equal((false, "Favorite"), (channel.IsFavorite, channel.FavoriteLabel));

        await channel.ToggleFavoriteCommand.ExecuteAsync(null);
        await video.ToggleFavoriteCommand.ExecuteAsync(null);
        await Until(() => channel.IsFavorite && video.IsFavorite);
        Assert.Equal("Unfavorite", video.FavoriteLabel);
        await video.ToggleFavoriteCommand.ExecuteAsync(null);
        await Until(() => !video.IsFavorite);

        Assert.True(channel.IsFavorite);
        Assert.Null(video.Alert);
        Assert.Equal([$"/profiles/{Profile}/favorites/{ChannelId}", $"/profiles/{Profile}/favorites/{Id(72)}", $"/profiles/{Profile}/favorites/{Id(72)}"],
            Queued(rig.SignedIn.Sync.Replica.Folder).Select(q => q.Path.Split('?')[0]));
    }

    private static async Task Detailed(MusicRig rig)
    {
        var added = rig.SignedIn.Time.GetUtcNow().ToUnixTimeMilliseconds();
        await rig.Write(db =>
        {
            const string file = "(SELECT media_file_id FROM edition_file WHERE edition_id = (SELECT id FROM edition WHERE item_id = ?1))";
            db.Execute("UPDATE item SET added_at = ?2 WHERE id = ?1", Id(72), added);
            db.Execute("UPDATE item_metadata SET external_id = 'dQw4w9WgXcQ' WHERE item_id = ?1", Id(72));
            db.Execute($"UPDATE media_file SET bitrate = 4000000 WHERE id = {file}", Id(72));
            db.Execute($"UPDATE track SET width = 1920 WHERE media_file_id = {file}", Id(72));
            db.Execute($"INSERT INTO track (id, media_file_id, stream_index, kind, language) VALUES (?2, {file}, 1, 'subtitle', 'eng')", Id(72), Id(720));
            db.Execute($"INSERT INTO chapter (id, media_file_id, position, start_ms) VALUES (?2, {file}, 0, 0), (?3, {file}, 1, 60000)", Id(72), Id(721), Id(722));
        }, "item", Id(72));
    }

    private static CapabilitySnapshot Snapshot() =>
        Capabilities.Snapshot(new DecoderSupport(true, true, true, true, true), new DeviceFacts(ClientName.Windows, 1920, 1080), true, QualityChoice.Auto);

    [Fact]
    public async Task AVideoDetailsListItsChaptersSubtitlesVideoAndWhenItWasAddedWithALinkToYouTube()
    {
        var (rig, _) = await YouTubeKit.Rig();
        await Detailed(rig);
        var vm = new VideoViewModel(rig.SignedIn, Id(72));

        await vm.AppearAsync();

        Assert.Equal(["Chapters", "Subtitles", "Video", "Added"], vm.Details.Select(d => d.Label));
        Assert.Equal(["2", "English", "1080p · H264 · 4 Mb/s"], vm.Details.Take(3).Select(d => d.Value));
        Assert.Equal(["1080p", "English"], vm.FormatParts.Select(p => p.Text));
        Assert.StartsWith("Today, ", vm.Details[3].Value);
        Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ", vm.SourceUri?.AbsoluteUri);

        var bare = new VideoViewModel(rig.SignedIn, Id(73));
        await bare.AppearAsync();
        Assert.Equal(["Video", "Added"], bare.Details.Select(d => d.Label));
        Assert.Null(bare.SourceUri);
    }

    [Fact]
    public async Task AVideoAsksHowItPlaysOnceWhileTheServerAnswersAndSaysIt()
    {
        var (rig, _) = await YouTubeKit.Rig();
        rig.Server.Json("POST", "/items/{id}/playability", """{"verdict":"remux"}""");
        await rig.Server.ReachAsync(rig.SignedIn, false);
        var vm = new VideoViewModel(rig.SignedIn, Id(72));
        vm.Attach(() => Task.FromResult(Snapshot()));
        await vm.AppearAsync();
        Assert.Equal("", vm.PlayabilityLine);

        await rig.Server.ReachAsync(rig.SignedIn, true);
        await Until(() => vm.PlayabilityLine.Length > 0);
        await vm.ReloadAsync();

        Assert.Equal("Remux on this device", vm.PlayabilityLine);
        Assert.False(vm.PlayabilityDirect);
        Assert.Single(rig.Server.Sent("POST", "/items/{id}/playability"));
    }

    [Fact]
    public async Task ADirectPlayVerdictIsFlaggedSoThePageSaysItInGreen()
    {
        var (rig, _) = await YouTubeKit.Rig();
        rig.Server.Json("POST", "/items/{id}/playability", """{"verdict":"direct_play"}""");
        var vm = new VideoViewModel(rig.SignedIn, Id(72));
        vm.Attach(() => Task.FromResult(Snapshot()));
        await vm.AppearAsync();

        await Until(() => vm.PlayabilityLine.Length > 0);

        Assert.Equal(("Direct play on this device", true), (vm.PlayabilityLine, vm.PlayabilityDirect));
    }

    [Fact]
    public async Task ANeighborReplacesTheVideoPageAndABareVideoPageAsksNothing()
    {
        var (rig, _) = await YouTubeKit.Rig();
        var vm = new VideoViewModel(rig.SignedIn, Id(72));
        List<Route> replaced = [];
        rig.SignedIn.Navigator.ReplaceRequested += replaced.Add;
        await vm.AppearAsync();

        vm.ReplaceWithCommand.Execute(vm.Next);

        Assert.Equal([vm.Next!.Route], replaced);
        Assert.Empty(rig.Routes);
        Assert.Equal("", vm.PlayabilityLine);
        Assert.Empty(rig.Server.Sent("POST", "/items/{id}/playability"));
    }

    private static Task Until(Func<bool> done) => MusicPlayerTests.Until(done);
}
