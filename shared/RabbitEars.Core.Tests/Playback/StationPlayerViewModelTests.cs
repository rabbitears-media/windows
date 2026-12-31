using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Playback;

public class StationPlayerViewModelTests
{
    private const string Station = "01a2cbfa-0000-7000-8000-000000000100";
    private const string Session = "01a2cbfa-0000-7000-8000-000000000101";
    private static readonly Guid Profile = Guid.Parse("01a2cbfa-61b6-774f-9e0a-6dc75db45d6d");
    private static readonly DateTimeOffset Start = new(2026, 12, 31, 18, 0, 0, TimeSpan.Zero);

    private static string At(DateTimeOffset at) => at.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

    private static string Program(string title, DateTimeOffset starts, DateTimeOffset ends) =>
        $$$"""{"item":{"kind":"movie","metadata":{"title":"{{{title}}}"}},"startsAt":"{{{At(starts)}}}","endsAt":"{{{At(ends)}}}"}""";

    private static string OnAir(string status, string? now, string? next) =>
        $$"""{"status":"{{status}}"{{(now is null ? "" : $",\"now\":{now}")}}{{(next is null ? "" : $",\"next\":{next}")}}}""";

    private static string StationJson(string onAir) =>
        $$"""{"id":"{{Station}}","name":"Marvel","kind":"movies","imageUrl":"/api/v2/stations/{{Station}}/image","onAir":{{onAir}}}""";

    private static string Stream(bool live, string key = "k1") => $$"""
        {"sessionId":"{{Session}}","mediaFileId":"01a2cbfa-0000-7000-8000-000000000102","entry":{"position":0,"verdict":"video_transcode"},
         "streamUrl":"/api/v2/streams/{{key}}/0/index.m3u8","streamKey":"{{key}}","streamKind":"hls","positionMs":1800000,"live":{{(live ? "true" : "false")}},
         "negotiated":{"bitrate":8000000,"width":1920,"height":1080,"verdict":"video_transcode"},"rungs":[],"sidecars":[]}
        """;

    private static readonly string Lantern = Program("Lantern", Start.AddMinutes(-30), Start.AddMinutes(60));
    private static readonly string Salt = Program("Salt and Ember", Start.AddMinutes(60), Start.AddMinutes(150));

    private static Me Me() => new() { ActiveProfileId = Profile, Profiles = [new Account { Id = Profile }] };

    private static FakeServer Server(string onAir, bool live = true) => new FakeServer()
        .Json("GET", "/stations/{id}", StationJson(onAir))
        .Json("POST", "/stations/{id}/playback", $$"""{"stream":{{Stream(live)}},"onAir":{{onAir}}}""", 201)
        .On("DELETE", "/playback/sessions/{id}", _ => FakeServer.Answer(204));

    private static async Task<StationPlayerViewModel> Tune(SignedIn signedIn, FakePlayer player)
    {
        var vm = new StationPlayerViewModel(signedIn, new StationPlayerRoute(Guid.Parse(Station)));
        vm.Attach(player, new DeviceFacts(ClientName.Xbox, 1920, 1080));
        await vm.AppearAsync();
        return vm;
    }

    private static JsonElement Body(FakeServer server, string method, string path, int index = 0) => server.Sent(method, path)[index].Json;

    [Fact]
    public async Task TuningInPlaysTheLiveStreamFromItsEdgeAndShowsWhatIsOn()
    {
        var time = new ManualTime(Start);
        var server = Server(OnAir("on_air", Lantern, Salt));
        var player = new FakePlayer();
        var vm = await Tune(server.SignIn(Me(), time: time), player);
        Assert.True(Body(server, "POST", "/stations/{id}/playback").GetProperty("live").GetBoolean());
        var source = Assert.Single(player.Opened);
        Assert.True(source.Live);
        Assert.Equal(0, source.StartMs);
        Assert.Equal("Marvel", vm.Title);
        Assert.Equal("On now: Lantern", vm.Subtitle);
        Assert.Equal("/api/v2/stations/" + Station + "/image", vm.Artwork);
        Assert.False(vm.OffersSubtitles);
        player.Move(1000);
        Assert.Equal(1 / 3.0, vm.Progress, 3);
        Assert.Equal("30:00", vm.ElapsedText);
        Assert.Equal("-1:00:00", vm.RemainingText);
    }

    [Fact]
    public async Task OffTheAirShowsTheIdentityAndTunesInWhenTheStationResumes()
    {
        var time = new ManualTime(Start);
        var resumes = Start.AddMinutes(1);
        var server = Server(OnAir("between_programs", null, Program("Salt and Ember", resumes, resumes.AddMinutes(90))));
        server.On("POST", "/stations/{id}/playback", _ => FakeServer.Answer(409,
            $$"""{"code":"off_air","message":"Nothing is on.","resumesAt":"{{At(resumes)}}"}"""));
        var player = new FakePlayer();
        var vm = await Tune(server.SignIn(Me(), time: time), player);
        Assert.True(vm.OffAir);
        Assert.Equal("Up next at 6:01 PM: Salt and Ember", vm.WaitingLine);
        Assert.Null(vm.Failure);
        Assert.Empty(player.Opened);
        server.Json("POST", "/stations/{id}/playback", $$"""{"stream":{{Stream(true)}},"onAir":{{OnAir("on_air", Program("Salt and Ember", resumes, resumes.AddMinutes(90)), null)}}}""", 201);
        await Wait.Ticking(time, () => player.Opened.Count == 1);
        Assert.True(time.GetUtcNow() >= resumes);
        Assert.False(vm.OffAir);
        Assert.Equal("On now: Salt and Ember", vm.Subtitle);
    }

    [Fact]
    public async Task AServerThatFailsIsAskedAgainLaterEachTime()
    {
        var time = new ManualTime(Start);
        var asks = new List<DateTimeOffset>();
        var server = Server(OnAir("on_air", Lantern, Salt));
        var onAir = OnAir("on_air", Lantern, Salt);
        server.On("POST", "/stations/{id}/playback", _ =>
        {
            lock (asks) asks.Add(time.GetUtcNow());
            return asks.Count < 3 ? FakeServer.Refusal(500, "internal") : FakeServer.Answer(201, $$"""{"stream":{{Stream(true)}},"onAir":{{onAir}}}""");
        });
        var player = new FakePlayer();
        var vm = await Tune(server.SignIn(Me(), time: time), player);
        Assert.NotNull(vm.Failure);
        await Wait.Ticking(time, () => player.Opened.Count == 1);
        Assert.Equal(3, asks.Count);
        Assert.InRange(asks[1] - asks[0], TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(6));
        Assert.InRange(asks[2] - asks[1], TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(11));
        Assert.Null(vm.Failure);
    }

    [Fact]
    public async Task ALiveStreamReadsWhatIsOnAtEachProgramChangeWithoutAskingAgain()
    {
        var time = new ManualTime(Start);
        var ending = Program("Lantern", Start.AddMinutes(-89), Start.AddSeconds(30));
        var server = Server(OnAir("on_air", ending, Salt));
        var player = new FakePlayer();
        var vm = await Tune(server.SignIn(Me(), time: time), player);
        server.Json("GET", "/stations/{id}", StationJson(OnAir("on_air", Program("Salt and Ember", Start.AddSeconds(30), Start.AddMinutes(90)), null)));
        await Wait.Ticking(time, () => vm.Subtitle == "On now: Salt and Ember");
        Assert.Single(server.Sent("POST", "/stations/{id}/playback"));
        Assert.Single(player.Opened);
    }

    [Fact]
    public async Task AProgramThatEndsAheadOfItsScheduleWaitsForItsEndThenTunesIn()
    {
        var time = new ManualTime(Start);
        var ending = Program("Lantern", Start.AddMinutes(-89), Start.AddSeconds(30));
        var server = Server(OnAir("on_air", ending, Salt), live: false);
        var player = new FakePlayer();
        await Tune(server.SignIn(Me(), time: time), player);
        player.End();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Single(server.Sent("POST", "/stations/{id}/playback"));
        await Wait.Ticking(time, () => player.Opened.Count == 2);
        Assert.True(time.GetUtcNow() >= Start.AddSeconds(30));
        Assert.Single(server.Sent("DELETE", "/playback/sessions/{id}"));
    }

    private static StationProgram Scheduled(string title, DateTimeOffset starts) =>
        new() { Item = new Item { Metadata = new ItemMetadata { Title = title } }, StartsAt = starts, EndsAt = starts.AddHours(1) };

    [Fact]
    public void AStationOffScheduleSaysWhenItIsBack()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 31, 18, 0, 0, TimeSpan.Zero));
        var tomorrow = new StationOnAir { Status = StationStatus.Off_schedule, Next = Scheduled("Lantern", new(2027, 1, 1, 20, 0, 0, TimeSpan.Zero)) };
        var tonight = new StationOnAir { Status = StationStatus.Off_schedule, Next = Scheduled("Lantern", new(2026, 12, 31, 20, 0, 0, TimeSpan.Zero)) };
        Assert.Equal("Back Friday at 8:00 PM", StationText.Waiting(tomorrow, time));
        Assert.Equal("Back today at 8:00 PM", StationText.Waiting(tonight, time));
        Assert.Equal("Off the air", StationText.Waiting(new StationOnAir { Status = StationStatus.Off_schedule }, time));
    }

    [Fact]
    public void AMusicStationsNextSongHasNoTime()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 31, 18, 0, 0, TimeSpan.Zero));
        var song = new StationProgram { Song = new MusicSong { Title = "Harbor", ArtistName = "The Gulls" }, StartsAt = time.GetUtcNow() };
        var onAir = new StationOnAir { Status = StationStatus.On_air, Now = song, Next = song };
        Assert.Equal(["On now: Harbor · The Gulls", "Next: Harbor · The Gulls"], StationText.Lines(onAir, PlaylistKind.Music, time));
        Assert.Equal("Next: Harbor · The Gulls at 6:00 PM", StationText.Lines(onAir, PlaylistKind.Movies, time)[1]);
    }
}
