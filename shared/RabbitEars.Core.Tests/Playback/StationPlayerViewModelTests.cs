using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Stations;
using static RabbitEars.Core.Tests.Stations.StationKit;

namespace RabbitEars.Core.Tests.Playback;

public class StationPlayerViewModelTests
{
    private const string Session = "01a2cbfa-0000-7000-8000-000000000101";
    private static readonly DateTimeOffset Start = new(2026, 12, 31, 18, 0, 0, TimeSpan.Zero);

    private static string At(DateTimeOffset at) => at.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

    private static string Stream(bool live, string key = "k1") => $$"""
        {"sessionId":"{{Session}}","mediaFileId":"01a2cbfa-0000-7000-8000-000000000102","entry":{"position":0,"verdict":"video_transcode"},
         "streamUrl":"/api/v2/streams/{{key}}/0/index.m3u8","streamKey":"{{key}}","streamKind":"hls","positionMs":1800000,"live":{{(live ? "true" : "false")}},
         "negotiated":{"bitrate":8000000,"width":1920,"height":1080,"verdict":"video_transcode"},"rungs":[],"sidecars":[]}
        """;

    private static string Airing(string title, DateTimeOffset starts, DateTimeOffset ends) =>
        $$$"""{"item":{"kind":"movie","metadata":{"title":"{{{title}}}"}},"startsAt":"{{{At(starts)}}}","endsAt":"{{{At(ends)}}}"}""";

    private static string OnAir(string? now = null, string? next = null) =>
        $$"""{"status":"on_air"{{(now is null ? "" : $",\"now\":{now}")}}{{(next is null ? "" : $",\"next\":{next}")}}}""";

    /// <summary>The server's answer to tuning in: the stream and what is on as it sees it.</summary>
    private static string Tuned(string onAir, bool live = true) => $$"""{"stream":{{Stream(live)}},"onAir":{{onAir}} }""";

    private static FakeServer Server(string? onAir = null, bool live = true) => new FakeServer()
        .Json("POST", "/stations/{id}/playback", Tuned(onAir ?? OnAir(), live), 201)
        .On("DELETE", "/playback/sessions/{id}", _ => FakeServer.Answer(204));

    /// <summary>A station in the replica with a cover, and programs of (title, start, end).</summary>
    private static async Task<Guid> Seed(SignedIn signedIn, params (string Title, DateTimeOffset Starts, DateTimeOffset Ends)[] programs)
    {
        Guid station = default;
        await WriteAsync(signedIn, (db, changes) =>
        {
            station = Station(db, changes, "Marvel");
            db.Execute("INSERT INTO cover (id, station_id, playlist_id, item_id, backdrop, created_at) VALUES (?1, ?2, ?3, NULL, 0, 1)", Guid.CreateVersion7(), station, PlaylistOf(db, station));
            foreach (var (title, starts, ends) in programs)
                Program(db, changes, station, title == "Lantern" ? Lantern : Movie(db, title), At(starts), At(ends));
        });
        return station;
    }

    private static async Task<StationPlayerViewModel> Tune(SignedIn signedIn, Guid station, FakePlayer player)
    {
        var vm = new StationPlayerViewModel(signedIn, new StationPlayerRoute(station));
        vm.Attach(player, new DeviceFacts(ClientName.Xbox, 1920, 1080));
        await vm.AppearAsync();
        return vm;
    }

    private static readonly string LanternAir = Airing("Lantern", Start.AddMinutes(-30), Start.AddMinutes(60));
    private static readonly string SaltAir = Airing("Salt and Ember", Start.AddMinutes(60), Start.AddMinutes(150));
    private static readonly string Ending = Airing("Lantern", Start.AddMinutes(-89), Start.AddSeconds(30));

    private static readonly (string, DateTimeOffset, DateTimeOffset) OnNow = ("Lantern", Start.AddMinutes(-30), Start.AddMinutes(60));
    private static readonly (string, DateTimeOffset, DateTimeOffset) UpNext = ("Salt and Ember", Start.AddMinutes(60), Start.AddMinutes(150));

    [Fact]
    public async Task TuningInPlaysTheLiveStreamFromItsEdgeAndShowsWhatIsOnFromTheReplica()
    {
        await UiThread.Enter();
        var time = new ManualTime(Start);
        var server = Server(OnAir(LanternAir, SaltAir));
        var signedIn = server.SignIn(AdultMe(), time: time);
        var station = await Seed(signedIn, OnNow, UpNext);
        var player = new FakePlayer();

        var vm = await Tune(signedIn, station, player);

        Assert.True(server.Sent("POST", "/stations/{id}/playback")[0].Json.GetProperty("live").GetBoolean());
        Assert.Empty(server.Sent("GET", "/stations/{id}"));
        var source = Assert.Single(player.Opened);
        Assert.True(source.Live);
        Assert.Equal(0, source.StartMs);
        Assert.Equal(("Marvel", "On now: Lantern"), (vm.Title, vm.Subtitle));
        Assert.StartsWith($"/api/v2/stations/{station}/image?v=", vm.Artwork);
        Assert.False(vm.OffersSubtitles);
        player.Move(1000);
        Assert.Equal(1 / 3.0, vm.Progress, 3);
        Assert.Equal("30:00", vm.ElapsedText);
        Assert.Equal("-1:00:00", vm.RemainingText);
    }

    [Fact]
    public async Task TheSystemControlsShowWhatIsOnAndOfferOnlyStopWhichLeaves()
    {
        await UiThread.Enter();
        var server = Server(OnAir(LanternAir, SaltAir));
        var signedIn = server.SignIn(AdultMe(), time: new ManualTime(Start));
        var station = await Seed(signedIn, OnNow, UpNext);
        var backs = 0;
        signedIn.Navigator.BackRequested += () => backs++;
        var player = new FakePlayer();
        await Tune(signedIn, station, player);
        var source = Assert.Single(player.Opened);
        Assert.True(source.StopOnly);

        player.ControlsStop();

        await Wait.Until(() => backs == 1);
        Assert.Single(server.Sent("DELETE", "/playback/sessions/{id}"));
        Assert.True(player.Closed);
    }

    [Fact]
    public async Task OffTheAirShowsTheIdentityAndTunesInWhenTheStationResumes()
    {
        await UiThread.Enter();
        var time = new ManualTime(Start);
        var resumes = Start.AddMinutes(1);
        var server = Server();
        server.On("POST", "/stations/{id}/playback", _ => FakeServer.Answer(409, $$"""{"code":"off_air","message":"Nothing is on.","resumesAt":"{{At(resumes)}}"}"""));
        var signedIn = server.SignIn(AdultMe(), time: time);
        var station = await Seed(signedIn, ("Salt and Ember", resumes, resumes.AddMinutes(90)));
        var player = new FakePlayer();

        var vm = await Tune(signedIn, station, player);

        Assert.True(vm.OffAir);
        Assert.Equal("Up next at 6:01 PM: Salt and Ember", vm.WaitingLine);
        Assert.Null(vm.Failure);
        Assert.Empty(player.Opened);
        server.Json("POST", "/stations/{id}/playback", Tuned(OnAir(Airing("Salt and Ember", resumes, resumes.AddMinutes(90)))), 201);
        await Wait.Ticking(time, () => player.Opened.Count == 1);
        Assert.True(time.GetUtcNow() >= resumes);
        Assert.False(vm.OffAir);
        Assert.Equal("On now: Salt and Ember", vm.Subtitle);
    }

    [Fact]
    public async Task AServerThatFailsIsAskedAgainLaterEachTime()
    {
        await UiThread.Enter();
        var time = new ManualTime(Start);
        var asks = new List<DateTimeOffset>();
        var server = Server();
        server.On("POST", "/stations/{id}/playback", _ =>
        {
            lock (asks) asks.Add(time.GetUtcNow());
            return asks.Count < 3 ? FakeServer.Refusal(500, "internal") : FakeServer.Answer(201, Tuned(OnAir()));
        });
        var signedIn = server.SignIn(AdultMe(), time: time);
        var station = await Seed(signedIn, OnNow, UpNext);
        var player = new FakePlayer();

        var vm = await Tune(signedIn, station, player);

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
        await UiThread.Enter();
        var time = new ManualTime(Start);
        var server = Server(OnAir(Ending, SaltAir));
        var signedIn = server.SignIn(AdultMe(), time: time);
        var station = await Seed(signedIn, ("Lantern", Start.AddMinutes(-89), Start.AddSeconds(30)), ("Salt and Ember", Start.AddSeconds(30), Start.AddMinutes(90)));
        var player = new FakePlayer();

        var vm = await Tune(signedIn, station, player);
        Assert.Equal("On now: Lantern", vm.Subtitle);
        await Wait.Ticking(time, () => vm.Subtitle == "On now: Salt and Ember");

        Assert.Single(server.Sent("POST", "/stations/{id}/playback"));
        Assert.Single(player.Opened);
    }

    [Fact]
    public async Task AProgramThatEndsAheadOfItsScheduleWaitsForItsEndThenTunesIn()
    {
        await UiThread.Enter();
        var time = new ManualTime(Start);
        var server = Server(OnAir(Ending, SaltAir), live: false);
        var signedIn = server.SignIn(AdultMe(), time: time);
        var station = await Seed(signedIn, ("Lantern", Start.AddMinutes(-89), Start.AddSeconds(30)), UpNext);
        var player = new FakePlayer();
        await Tune(signedIn, station, player);

        player.End();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Single(server.Sent("POST", "/stations/{id}/playback"));
        await Wait.Ticking(time, () => player.Opened.Count == 2);

        Assert.True(time.GetUtcNow() >= Start.AddSeconds(30));
        Assert.Single(server.Sent("DELETE", "/playback/sessions/{id}"));
    }
}
