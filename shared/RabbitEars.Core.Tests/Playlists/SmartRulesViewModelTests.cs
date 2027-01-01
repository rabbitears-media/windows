using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Playlists;

public class SmartRulesViewModelTests
{
    private static readonly string Rules = """{"match":"any","groups":[{"match":"all","conditions":[{"field":"year","operator":"ge","number":1990},{"field":"genre","operator":"is","text":"Drama"}]}],"order":{"field":"year","descending":true,"limit":25,"playDays":30}}""";

    private SignedIn? session;

    private (SmartRulesViewModel Vm, FakeServer Server, Trail Trail) Editor(SmartRulesTarget target, FakeServer? server = null)
    {
        server ??= new FakeServer();
        var signedIn = session = server.SignIn(Adult());
        return (new SmartRulesViewModel(signedIn, target), server, new Trail(signedIn));
    }

    private static Playlist Smart(string name = "Drama") => new() { Id = P(7), Name = name, Kind = PlaylistKind.Movies, Smart = true };

    private static JsonElement Put(FakeServer server) => JsonDocument.Parse(Assert.Single(server.Sent("PUT", $"{Base}/{{id}}/rules")).Body!).RootElement;

    [Fact]
    public async Task ANewPlaylistStartsFromOneBlankRowAndSavesNothingUntilTheRowIsValid()
    {
        var (vm, server, _) = Editor(SmartRulesTarget.ForNewPlaylist("Drama", PlaylistKind.Movies));
        await vm.LoadAsync();
        Assert.Equal(("New smart playlist", true, false, false), (vm.Title, vm.Ready, vm.NamesList, vm.CanRemove));
        var row = vm.Groups[0].Conditions[0];
        Assert.Equal(SmartField.Title, row.Field);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(("Enter a value.", false), (row.Error, vm.IsDone));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task SavingANewPlaylistMakesItThenSetsItsRulesAndOpensIt()
    {
        var (vm, server, trail) = Editor(SmartRulesTarget.ForNewPlaylist("  Drama ", PlaylistKind.Movies));
        server.Json("POST", Base, Playlist(9, "Drama", smart: false), 201).Json("PUT", $"{Base}/{{id}}/rules", Rules);
        var row = vm.Groups[0].Conditions[0];
        row.Field = SmartField.Year;
        row.Operator = SmartOperator.Ge;
        row.Value = " 1990 ";
        vm.Limit = "25";
        vm.OrderField = SmartField.Year;
        vm.Descending = true;
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(("Drama", "movies"), await session!.Sync.Replica.ReadAsync(db => db.Rows("SELECT name, kind FROM playlist", r => (r.GetString(0), r.GetString(1))).Single()));
        var body = Put(server);
        Assert.Equal("all", body.GetProperty("match").GetString());
        var condition = body.GetProperty("groups")[0].GetProperty("conditions")[0];
        Assert.Equal(("year", "ge", 1990), (condition.GetProperty("field").GetString(), condition.GetProperty("operator").GetString(), condition.GetProperty("number").GetInt32()));
        var order = body.GetProperty("order");
        Assert.Equal(("year", true, 25), (order.GetProperty("field").GetString(), order.GetProperty("descending").GetBoolean(), order.GetProperty("limit").GetInt32()));
        Assert.True(vm.IsDone);
        Assert.Equal(new PlaylistRoute(vm.CreatedPlaylistId!.Value), Assert.Single(trail.Routes));
        Assert.Equal(vm.CreatedPlaylistId, Assert.Single(server.Sent("PUT", $"{Base}/{{id}}/rules")).Path.Split('/')[^2] is { } id ? Guid.Parse(id) : null);
    }

    [Fact]
    public async Task RulesTheServerRefusesDeleteTheNewPlaylistAgainAndMarkTheRowAtFault()
    {
        var (vm, server, trail) = Editor(SmartRulesTarget.ForNewPlaylist("Drama", PlaylistKind.Movies));
        server.Json("POST", Base, Playlist(9, "Drama"), 201).Json("DELETE", $"{Base}/{{id}}", "", 204);
        server.On("PUT", $"{Base}/{{id}}/rules", _ => FakeServer.Answer(400,
            """{"code":"bad_request","message":"Refused.","fields":[{"field":"groups.0.conditions.0.text","message":"Too long."},{"field":"order.limit","message":"Too many."},{"field":"groups","message":"Nope."}]}"""));
        vm.Groups[0].Conditions[0].Value = "x";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(0, await session!.Sync.Replica.ReadAsync(db => db.Long("SELECT count(*) FROM playlist")));
        Assert.Equal(("Too long.", "Too many.", "Nope.", false), (vm.Groups[0].Conditions[0].Error, vm.OrderError, vm.Error, vm.IsDone));
        Assert.Empty(trail.Routes);
        Assert.True(vm.CanSave);
    }

    [Fact]
    public async Task AnExistingPlaylistsRulesAreReadAndSavedBackWithItsRenameAndUntouchedPlayDays()
    {
        var (vm, server, _) = Editor(SmartRulesTarget.ForPlaylist(Smart()));
        server.Json("GET", $"{Base}/{{id}}/rules", Rules).Json("PUT", $"{Base}/{{id}}/rules", Rules).Json("PUT", $"{Base}/{{id}}", Playlist(7, "Dramas", smart: true));
        Assert.False(vm.Ready);
        await session!.Sync.Replica.WriteAsync(db =>
        {
            db.Execute("INSERT INTO playlist (id, account_id, owner_id, name, kind, station_owned) VALUES (?1, ?2, ?2, 'Drama', 'movies', 0)", P(7), Profile);
            return (0, ReplicaChanges.None);
        });
        await vm.LoadAsync();
        Assert.Equal((true, true, "Edit rules"), (vm.Ready, vm.NamesList, vm.Title));
        var rows = vm.Groups[0].Conditions;
        Assert.Equal([SmartField.Year, SmartField.Genre], rows.Select(r => r.Field));
        Assert.Equal(["1990", "Drama"], rows.Select(r => r.Value));
        Assert.Equal(("25", true, SmartField.Year), (vm.Limit, vm.Descending, vm.OrderField));
        vm.Name = "Dramas";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(30, Put(server).GetProperty("order").GetProperty("playDays").GetInt32());
        Assert.Equal("Dramas", await session!.Sync.Replica.ReadAsync(db => db.Rows("SELECT name FROM playlist WHERE id = ?1", r => r.GetString(0), P(7)).Single()));
        Assert.True(vm.IsDone);
    }

    [Fact]
    public async Task RulesThisClientDoesNotUnderstandAreNeverSavedOver()
    {
        var (vm, server, _) = Editor(SmartRulesTarget.ForPlaylist(Smart()));
        server.Json("GET", $"{Base}/{{id}}/rules", """{"match":"all","groups":[{"match":"all","conditions":[{"field":"mood","operator":"is","text":"x"}]}]}""");
        await vm.LoadAsync();
        Assert.Equal((false, SmartRulesViewModel.UnknownRules), (vm.Ready, vm.Error));
        Assert.False(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task RulesThatCannotBeReadSayWhy()
    {
        var (vm, server, _) = Editor(SmartRulesTarget.ForPlaylist(Smart()));
        server.On("GET", $"{Base}/{{id}}/rules", _ => FakeServer.Refusal(404, "not_found", "No such playlist."));
        await vm.LoadAsync();
        Assert.Equal((false, "No such playlist."), (vm.Ready, vm.Error));
    }

    [Theory]
    [InlineData("12x", false)]
    [InlineData("1.5", false)]
    [InlineData("+3", false)]
    [InlineData("", false)]
    [InlineData("-3", true)]
    [InlineData("1990", true)]
    public async Task ANumberRowTakesAWholeNumber(string text, bool valid)
    {
        var (vm, server, _) = Editor(SmartRulesTarget.ForNewPlaylist("Drama", PlaylistKind.Movies));
        server.Json("POST", Base, Playlist(9, "Drama"), 201).Json("PUT", $"{Base}/{{id}}/rules", Rules);
        var row = vm.Groups[0].Conditions[0];
        row.Field = SmartField.Year;
        row.Value = text;
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(valid, vm.IsDone);
        Assert.Equal(valid ? null : "Enter a whole number.", row.Error);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("1", true)]
    [InlineData("1000", true)]
    [InlineData("0", false)]
    [InlineData("1001", false)]
    [InlineData("ten", false)]
    [InlineData("99999999999", false)]
    public async Task TheLimitIsBlankOrWholeFromOneToAThousand(string limit, bool valid)
    {
        var (vm, server, _) = Editor(SmartRulesTarget.ForNewPlaylist("Drama", PlaylistKind.Movies));
        server.Json("POST", Base, Playlist(9, "Drama"), 201).Json("PUT", $"{Base}/{{id}}/rules", Rules);
        vm.Groups[0].Conditions[0].Value = "x";
        vm.Limit = limit;
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal((valid, valid ? null : "Enter a whole number from 1 to 1000, or leave it blank."), (vm.IsDone, vm.OrderError));
    }

    [Fact]
    public void RowsAndGroupsAreCappedAndTheLastRowStays()
    {
        var (vm, _, _) = Editor(SmartRulesTarget.ForNewPlaylist("Drama", PlaylistKind.Movies));
        Assert.False(vm.RemoveConditionCommand.CanExecute(vm.Groups[0].Conditions[0]));
        for (var i = 0; i < SmartRulesViewModel.GroupLimit - 1; i++) vm.AddGroupCommand.Execute(null);
        Assert.Equal((20, false, "of these groups"), (vm.Groups.Count, vm.CanAddGroup, vm.MatchNoun));
        for (var i = 0; i < 30; i++) vm.AddConditionCommand.Execute(vm.Groups[0]);
        Assert.Equal((50, false), (vm.Groups.Sum(g => g.Conditions.Count), vm.CanAddCondition));
        Assert.False(vm.AddConditionCommand.CanExecute(vm.Groups[0]));
        var only = vm.Groups[1].Conditions[0];
        vm.RemoveConditionCommand.Execute(only);
        Assert.Equal(19, vm.Groups.Count);
    }

    [Fact]
    public void TheDraftsFollowTheCountsTheButtonsNeed()
    {
        var (vm, _, _) = Editor(SmartRulesTarget.ForNewPlaylist("Drama", PlaylistKind.Movies));
        Assert.Equal((false, true, false), (vm.Groups[0].ShowsMatch, vm.Groups[0].CanAdd, vm.Groups[0].Conditions[0].CanRemove));
        vm.AddGroupCommand.Execute(null);
        Assert.Equal((true, true, true), (vm.Groups[1].ShowsMatch, vm.Groups[0].ShowsMatch, vm.Groups[1].Conditions[0].CanRemove));
        vm.AddConditionCommand.Execute(vm.Groups[0]);
        Assert.True(vm.Groups[0].Conditions[0].CanRemove);
    }

    [Fact]
    public void WithOneGroupTheTopMatchIsTheGroupsAndSavesAsAll()
    {
        var (vm, _, _) = Editor(SmartRulesTarget.ForNewPlaylist("Drama", PlaylistKind.Movies));
        vm.TopMatch = SmartMatch.Any;
        Assert.Equal((SmartMatch.Any, "of these conditions", SmartMatch.Any, SmartMatch.All), (vm.Groups[0].Match, vm.MatchNoun, vm.TopMatch, vm.Body().Match));
        vm.AddGroupCommand.Execute(null);
        Assert.Equal(("of these groups", SmartMatch.All), (vm.MatchNoun, vm.TopMatch));
    }

    [Fact]
    public void ChoosingAFieldOfAnotherTypeResetsItsOperatorAndValue()
    {
        var (vm, _, _) = Editor(SmartRulesTarget.ForNewPlaylist("Drama", PlaylistKind.Movies));
        var row = vm.Groups[0].Conditions[0];
        row.Operator = SmartOperator.StartsWith;
        row.Value = "x";
        row.Field = SmartField.Genre;
        Assert.Equal(("x", row.Operators[0].Value), (row.Value, row.Operator));
        row.Field = SmartField.Year;
        Assert.Equal(("", SmartValueType.Number), (row.Value, row.Type));
        Assert.False(vm.UsesPersonal);
        row.Field = SmartField.Watched;
        Assert.True(vm.UsesPersonal);
    }

    [Fact]
    public async Task AStationsRulesAreItsPlaylistsAndTheOwnerIsAskedToReschedule()
    {
        var station = new Station { Id = P(5), PlaylistId = P(505), Kind = PlaylistKind.Movies, Smart = false };
        var (vm, server, _) = Editor(SmartRulesTarget.ForStation(station));
        server.Json("PUT", $"{Base}/{{id}}/rules", Rules);
        vm.Groups[0].Conditions[0].Value = "x";
        Assert.Equal(("Station rules", false, true), (vm.Title, vm.NamesList, vm.AsksReschedule));
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Contains(Id(505), Assert.Single(server.Sent("PUT", $"{Base}/{{id}}/rules")).Path);
        await vm.RescheduleAsync();
        await session!.Sync.Queue.FlushAsync();
        var queued = Assert.Single(server.Sent("POST", "/sync/actions").SelectMany(s => s.Json.GetProperty("actions").EnumerateArray()), a => a.GetProperty("operationId").GetString() == "rescheduleStation");
        Assert.Contains(Id(5), queued.GetProperty("path").GetString());
    }
}
