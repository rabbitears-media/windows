using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Stations;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Stations;

public class StationEditViewModelTests
{
    private static (StationEditViewModel Vm, FakeServer Server, Trail Trail) New(Guid? station = null, string? existing = null, Me? me = null, AddTarget? adds = null)
    {
        var server = new FakeServer();
        if (existing is not null) server.Json("GET", "/stations/{id}", existing);
        var signedIn = server.SignIn(me ?? Adult());
        return (new StationEditViewModel(signedIn, new StationEditRoute(station, adds)), server, new Trail(signedIn));
    }

    private const string Entries = $"/profiles/{{id}}/playlists/{{id}}/entries";

    private static string Body(FakeServer server, string method) => Assert.Single(server.Sent(method, method == "POST" ? "/stations" : "/stations/{id}")).Body!;

    [Fact]
    public async Task ANewStationSendsWhatWasEnteredAndOpensOnceMade()
    {
        var (vm, server, trail) = New();
        server.Json("POST", "/stations", Station(9, "Marvel"), 201);
        await vm.AppearAsync();
        Assert.False(vm.CanSave);
        vm.Name = "  Marvel  ";
        vm.Order = StationOrder.Random;
        vm.Visibility = StationInput_visibility.Household;
        Assert.True(vm.CanSave);
        await vm.SaveCommand.ExecuteAsync(null);
        var sent = JsonDocument.Parse(Body(server, "POST")).RootElement;
        Assert.Equal(
            new[] { "movies", "Marvel", "random", "hour", "household" },
            new[] { "kind", "name", "order", "timing", "visibility" }.Select(k => sent.GetProperty(k).GetString()));
        Assert.Equal(1, trail.Backs);
        Assert.Equal(new StationRoute(Guid.Parse(Id(9))), Assert.Single(trail.Routes));
    }

    [Fact]
    public void TheKindDecidesTheTimingUntilTheStationExists()
    {
        var (vm, _, _) = New();
        Assert.Equal(StationTiming.Hour, vm.Timing);
        vm.Kind = PlaylistKind.Tv;
        Assert.Equal(StationTiming.Half_hour, vm.Timing);
        vm.Kind = PlaylistKind.Music;
        Assert.Equal(StationTiming.Continuous, vm.Timing);
        vm.Kind = PlaylistKind.Youtube;
        Assert.Equal(StationTiming.Continuous, vm.Timing);
    }

    [Fact]
    public async Task ContinuousSendsNoDaysOrTimesAndChosenSendsTheSelectedDaysInWeekOrder()
    {
        var (vm, server, _) = New();
        server.Json("POST", "/stations", Station(9, "Marvel"), 201);
        vm.Name = "Marvel";
        vm.Days[4].IsOn = true;
        vm.Days[0].IsOn = true;
        vm.AddTimeRangeCommand.Execute(null);
        await vm.SaveCommand.ExecuteAsync(null);
        var continuous = JsonDocument.Parse(Body(server, "POST")).RootElement;
        Assert.Empty(continuous.GetProperty("days").EnumerateArray());
        Assert.Empty(continuous.GetProperty("times").EnumerateArray());

        server.Requests.Clear();
        vm.ScheduleChosen = true;
        await vm.SaveCommand.ExecuteAsync(null);
        var chosen = JsonDocument.Parse(Body(server, "POST")).RootElement;
        Assert.Equal(["monday", "friday"], chosen.GetProperty("days").EnumerateArray().Select(d => d.GetString()));
        var range = Assert.Single(chosen.GetProperty("times").EnumerateArray());
        Assert.Equal(("18:00", "22:00"), (range.GetProperty("from").GetString(), range.GetProperty("to").GetString()));
        Assert.False(range.TryGetProperty("id", out _));
    }

    [Fact]
    public async Task ARangeHoldingNoStartIsRefusedHereInTheServersWords()
    {
        var (vm, server, _) = New();
        vm.Name = "Marvel";
        vm.ScheduleChosen = true;
        vm.Times.Add(new TimeRangeDraft("20:05", "20:25"));
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal("20:05 to 20:25 holds no hour start, so nothing would air", vm.ScheduleError);
        Assert.Empty(server.Requests);
        vm.Timing = StationTiming.Continuous;
        server.Json("POST", "/stations", Station(9, "Marvel"), 201);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Null(vm.ScheduleError);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task ARefusalPutsItsMessageUnderTheFieldItNames()
    {
        var (vm, server, trail) = New();
        server.Json("POST", "/stations", """{"code":"bad_request","message":"Refused.","fields":[{"field":"name","message":"Too long."},{"field":"times[0].to","message":"Not a time."},{"field":"playlistId","message":"Not yours."}]}""", 400);
        vm.Name = "Marvel";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(("Too long.", "Not a time.", "Not yours."), (vm.NameError, vm.ScheduleError, vm.FormError));
        Assert.Empty(trail.Routes);
        Assert.False(vm.Busy);

        server.Json("POST", "/stations", """{"code":"forbidden","message":"A kid cannot."}""", 403);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal((null, null, "A kid cannot."), (vm.NameError, vm.ScheduleError, vm.FormError));
    }

    [Fact]
    public async Task AnEditLoadsTheStationKeepsItsKindAndAChangedRangeLosesItsId()
    {
        var kept = Id(70);
        var changed = Id(71);
        var existing = Station(9, "Marvel", "tv", extra: $",\"rating\":\"TV-14\"")
            .Replace("\"days\":[]", "\"days\":[\"saturday\",\"monday\"]")
            .Replace("\"times\":[]", $"\"times\":[{{\"id\":\"{kept}\",\"from\":\"18:00\",\"to\":\"22:00\"}},{{\"id\":\"{changed}\",\"from\":\"09:00\",\"to\":\"10:00\"}}]")
            .Replace("\"timing\":\"hour\"", "\"timing\":\"half_hour\"");
        var (vm, server, trail) = New(Guid.Parse(Id(9)), existing);
        server.Json("PUT", "/stations/{id}", existing);
        server.Json("POST", "/stations/{id}/reschedule", existing);
        await vm.AppearAsync();
        Assert.Equal(("Marvel", PlaylistKind.Tv, "TV station", "TV-14", true), (vm.Name, vm.Kind, vm.KindLabel, vm.RatingLabel, vm.ScheduleChosen));
        Assert.Equal(StationTiming.Half_hour, vm.Timing);
        Assert.Equal(["Mon", "Sat"], vm.Days.Where(d => d.IsOn).Select(d => d.Label));
        vm.Kind = PlaylistKind.Movies;
        Assert.Equal(StationTiming.Half_hour, vm.Timing);
        vm.Kind = PlaylistKind.Tv;

        vm.Times[1].ToTime = TimeSpan.FromHours(11);
        await vm.SaveCommand.ExecuteAsync(null);
        var times = JsonDocument.Parse(Body(server, "PUT")).RootElement.GetProperty("times").EnumerateArray().ToList();
        Assert.Equal(kept, times[0].GetProperty("id").GetString());
        Assert.False(times[1].TryGetProperty("id", out _));
        Assert.Equal("11:00", times[1].GetProperty("to").GetString());
        Assert.True(vm.AsksReschedule);
        Assert.Empty(trail.Routes);
        Assert.Equal(0, trail.Backs);

        await vm.RescheduleAsync(now: true);
        Assert.Single(server.Sent("POST", "/stations/{id}/reschedule"));
        Assert.Equal(1, trail.Backs);
        Assert.False(vm.AsksReschedule);
    }

    [Fact]
    public async Task LaterRescheduleNothingAndAServerStationSendsNoVisibility()
    {
        var existing = Station(9, "Marvel").Replace("\"visibility\":\"private\"", "\"visibility\":\"server\"");
        var (vm, server, trail) = New(Guid.Parse(Id(9)), existing);
        server.Json("PUT", "/stations/{id}", existing);
        await vm.AppearAsync();
        Assert.True(vm.IsServerWide);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.False(JsonDocument.Parse(Body(server, "PUT")).RootElement.TryGetProperty("visibility", out _));
        await vm.RescheduleAsync(now: false);
        Assert.Empty(server.Sent("POST", "/stations/{id}/reschedule"));
        Assert.Equal(1, trail.Backs);
    }

    [Fact]
    public async Task DeletingLeavesTheEditorAndTheStationsPageAndARefusalStays()
    {
        var (vm, server, trail) = New(Guid.Parse(Id(9)), Station(9, "Marvel"));
        server.Json("DELETE", "/stations/{id}", "", 204);
        await vm.AppearAsync();
        Assert.Equal("Delete “Marvel”?", vm.DeleteQuestion);
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(2, trail.Backs);

        server.On("DELETE", "/stations/{id}", _ => FakeServer.Refusal(403, "forbidden", "Only its owner."));
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(("Only its owner.", 2), (vm.FormError, trail.Backs));
    }

    [Fact]
    public async Task ARangesTimePickerAndItsTextAgree()
    {
        var range = new TimeRangeDraft("18:30", "02:05");
        Assert.Equal((TimeSpan.FromMinutes(18 * 60 + 30), TimeSpan.FromMinutes(125)), (range.FromTime, range.ToTime));
        range.FromTime = TimeSpan.FromMinutes(9 * 60 + 5);
        Assert.Equal("09:05", range.From);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ANewStationMadeForATitleTakesItsKindPutsItInAndClosesWithoutOpeningIt()
    {
        var (vm, server, trail) = New(adds: new AddTarget(PlaylistKind.Tv, Guid.Parse(Id(50))));
        server.Json("POST", "/stations", Station(9, "Sitcoms", "tv"), 201).Json("POST", Entries, "{}", 201);
        Assert.Equal((PlaylistKind.Tv, StationTiming.Half_hour), (vm.Kind, vm.Timing));
        vm.Name = "Sitcoms";
        await vm.SaveCommand.ExecuteAsync(null);
        var added = Assert.Single(server.Sent("POST", Entries));
        Assert.Contains(Id(509), added.Path);
        Assert.Equal(Id(50), added.Json.GetProperty("itemId").GetString());
        Assert.Equal((1, 0, false), (trail.Backs, trail.Routes.Count, vm.CanSave));
    }

    [Fact]
    public async Task ANewStationForATitleOfSeveralEditionsAsksWhichThenPutsThatOneIn()
    {
        var (vm, server, trail) = New(adds: new AddTarget(PlaylistKind.Movies, Guid.Parse(Id(50))));
        var calls = 0;
        server.Json("POST", "/stations", Station(9, "Marvel"), 201)
            .On("POST", Entries, _ => ++calls == 1
                ? FakeServer.Answer(400, """{"code":"bad_request","message":"Choose an edition.","fields":[{"field":"editionId","message":"Choose an edition."}]}""")
                : FakeServer.Answer(201, "{}"))
            .Json("GET", "/items/{id}", $$"""{"id":"{{Id(50)}}","kind":"movie","editions":[{"id":"{{Id(901)}}","name":"Theatrical"},{"id":"{{Id(902)}}","name":"Extended"}]}""");
        vm.Name = "Marvel";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal((true, 0, false), (vm.AsksEdition, trail.Backs, vm.CanSave));
        Assert.Equal(["Theatrical", "Extended"], vm.Editions.Select(e => e.Label));

        await vm.ChooseEditionCommand.ExecuteAsync(vm.Editions[1]);
        Assert.Equal(Id(902), server.Sent("POST", Entries)[^1].Json.GetProperty("editionId").GetString());
        Assert.Single(server.Sent("POST", "/stations"));
        Assert.Equal((false, 1), (vm.AsksEdition, trail.Backs));
    }

    [Fact]
    public async Task ARefusedAddSaysWhyAndNeverMakesASecondStation()
    {
        var (vm, server, trail) = New(adds: new AddTarget(PlaylistKind.Movies, CollectionId: Guid.Parse(Id(60))));
        server.Json("POST", "/stations", Station(9, "Marvel"), 201)
            .On("POST", Entries, _ => FakeServer.Refusal(400, "wrong_kind", "The item does not belong in this kind of playlist."));
        vm.Name = "Marvel";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(("The item does not belong in this kind of playlist.", false, 0), (vm.FormError, vm.CanSave, trail.Backs));
    }

    [Fact]
    public void AnExistingStationIgnoresWhatTheRouteAdds()
    {
        var (vm, _, _) = New(Guid.Parse(Id(9)), adds: new AddTarget(PlaylistKind.Music, Guid.Parse(Id(50))));
        Assert.Equal(PlaylistKind.Movies, vm.Kind);
    }
}
