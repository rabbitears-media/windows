using System.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Tests.Playback;

public class ChapterStripTests
{
    private static readonly Guid Profile = Guid.Parse("01a2cfb3-64c8-78ca-8d17-bd2827ad9daf");
    private const string Movie = "01a2cfb3-6504-7357-9182-5679fc5a64ed";
    private const string FileId = "01a2cfb3-6506-71c7-a749-efe566e1dc9a";

    // The first chapter starts 30 s in; the third has no title.
    private const string File = $$"""
        {"id":"{{FileId}}","itemId":"{{Movie}}","durationMs":5400000,"tracks":[],
         "chapters":[
           {"id":"01a2cbfa-0000-7000-8000-000000000008","position":0,"startMs":30000,"title":"Opening"},
           {"id":"01a2cbfa-0000-7000-8000-000000000009","position":1,"startMs":600000,"title":"Lighthouse Keeper"},
           {"id":"01a2cbfa-0000-7000-8000-00000000000a","position":2,"startMs":1804000}]}
        """;

    private const string Stream = $$"""
        {"sessionId":"01a2cfb3-653a-77de-a809-83e7fac40b77","mediaFileId":"{{FileId}}","entry":{"position":0,"verdict":"direct_play"},
         "streamUrl":"/api/v2/streams/k1/0/index.m3u8","streamKey":"k1","streamKind":"hls","positionMs":0,
         "negotiated":{"bitrate":8000000,"width":1920,"height":1080,"verdict":"direct_play"}, "rungs":[],"sidecars":[],
         "previews":{"intervalMs":10000,"count":540,"width":320,"height":180,"frameUrl":"/api/v2/streams/k1/0/previews/{n}.jpg","bifUrl":"/b"} }
        """;

    private readonly FakePlayer player = new() { DurationMs = 5_400_000 };

    private async Task<ChapterStrip> Open()
    {
        var server = new FakeServer()
            .Json("GET", "/items/{id}", Contract.Read("current", "getItem-movie.json"))
            .Json("POST", "/playback/sessions", Stream, 201)
            .Json("GET", "/media-files/{id}", File)
            .On("PUT", "/playback/sessions/{id}/position", _ => FakeServer.Answer(204))
            .On("DELETE", "/playback/sessions/{id}", _ => FakeServer.Answer(204));
        var me = new Me { ActiveProfileId = Profile, Profiles = [new Account { Id = Profile }] };
        var vm = new PlayerViewModel(server.SignIn(me), new PlayerRoute(new PlayRequest(Guid.Parse(Movie))));
        vm.Attach(player, new DeviceFacts(ClientName.Xbox, 1920, 1080));
        await vm.AppearAsync();
        await Wait.Until(() => vm.ChapterRows.Count == 3);
        return new ChapterStrip(vm);
    }

    [Fact]
    public async Task EachCardShowsTheFrameAfterItsStartItsLabelAndTimeAndFocusStartsOnThePlayingOne()
    {
        await UiThread.Enter();
        var strip = await Open();
        player.Move(700_000);
        Assert.Equal(1, strip.Open());
        Assert.Equal(["1 · Opening", "2 · Lighthouse Keeper", "Chapter 3"], strip.Cards.Select(c => c.Label));
        Assert.Equal(["0:30", "10:00 · Playing", "30:04"], strip.Cards.Select(c => c.Time));
        Assert.Equal([false, true, false], strip.Cards.Select(c => c.Playing));
        // On a frame's own time, the next one; between frames, the one after.
        Assert.Equal(
            ["4.jpg", "61.jpg", "181.jpg"],
            strip.Cards.Select(c => c.Frame!.ToString().Split('/')[^1]));
    }

    [Fact]
    public async Task BeforeTheFirstChapterNoneIsPlayingAndFocusStartsOnTheFirst()
    {
        await UiThread.Enter();
        var strip = await Open();
        player.Move(10_000);
        Assert.Equal(0, strip.Open());
        Assert.DoesNotContain(strip.Cards, c => c.Playing);
    }

    [Fact]
    public async Task PlayingFollowsThePlayheadWhileTheStripIsOpen()
    {
        await UiThread.Enter();
        var strip = await Open();
        player.Move(700_000);
        strip.Open();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)strip.Cards[2]).PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        player.Move(1_810_000);
        strip.Follow();
        Assert.Equal([false, false, true], strip.Cards.Select(c => c.Playing));
        Assert.Equal("30:04 · Playing", strip.Cards[2].Time);
        Assert.Contains(nameof(ChapterCard.Time), changed);
    }

    [Fact]
    public async Task PickingACardPlaysFromItsChapter()
    {
        await UiThread.Enter();
        var strip = await Open();
        player.Move(700_000);
        player.Pause();
        strip.Open();
        strip.Pick(strip.Cards[0]);
        Assert.Equal([30_000L], player.Seeks);
        Assert.Equal(PlayerState.Playing, player.State);
    }
}
