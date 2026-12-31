using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Playlists;

public class PlaylistSharesViewModelTests
{
    private static string Cand(int n, string name, string kind, int household = 2, string extra = "") =>
        $$"""{"profileId":"{{Id(n)}}","name":"{{name}}","kind":"{{kind}}","householdId":"{{Id(household)}}","color":"#336699"{{extra}}}""";

    private static (PlaylistSharesViewModel Vm, FakeServer Server) Open(string[] candidates, string[]? shares = null, string[]? householdShares = null, string[]? households = null)
    {
        var server = new FakeServer()
            .Json("GET", $"/profiles/{Profile}/share-households", $$"""{"items":[{{string.Join(',', households ?? [$$"""{"id":"{{Id(2)}}","name":"Home","profiles":3}"""])}}]}""")
            .Paged($"/profiles/{Profile}/share-candidates", candidates)
            .Paged($"{Base}/{{id}}/shares", shares ?? [])
            .Paged($"{Base}/{{id}}/household-shares", householdShares ?? []);
        return (new PlaylistSharesViewModel(server.SignIn(Adult()), P(7), "Weekend"), server);
    }

    [Fact]
    public async Task EveryoneItMayGoToIsListedWithTheAccessTheyHaveAndWhatTheyMayBeGiven()
    {
        var (vm, _) = Open(
            [Cand(11, "Ann", "adult"), Cand(12, "Kit", "kid")],
            [$$"""{"profileId":"{{Id(11)}}","name":"Ann","kind":"adult","access":"write"}"""],
            [$$"""{"householdId":"{{Id(2)}}","name":"Home","access":"read"}"""]);
        await vm.AppearAsync();
        Assert.Equal("Share “Weekend”", vm.Title);
        var (ann, kit) = (vm.People[0], vm.People[1]);
        Assert.Equal(("Ann", PlaylistShareAccess.Write, "Can edit", "A", "#336699", null), (ann.Title, ann.Access, ann.AccessLabel, ann.Initial, ann.Color, ann.Subtitle));
        Assert.Equal(["Not shared", "Can view", "Can edit"], ann.Choices.Select(c => c.Label));
        Assert.Equal(("Kid", "Not shared"), (kit.Subtitle, kit.AccessLabel));
        Assert.Equal(["Not shared", "Can view"], kit.Choices.Select(c => c.Label));
        var home = Assert.Single(vm.Households);
        Assert.Equal(("Home", "3 profiles", true, PlaylistShareAccess.Read), (home.Title, home.Subtitle, home.IsHousehold, home.Access));
    }

    [Fact]
    public async Task ProfilesNameTheirHouseholdOnlyWhenTheOwnerIsInSeveral()
    {
        var two = new[] { $$"""{"id":"{{Id(2)}}","name":"Home","profiles":3}""", $$"""{"id":"{{Id(3)}}","name":"Cabin","profiles":2}""" };
        var (vm, _) = Open([Cand(11, "Ann", "adult"), Cand(12, "Kit", "kid", 3)], households: two);
        await vm.AppearAsync();
        Assert.Equal(["Home", "Cabin · Kid"], vm.People.Select(p => p.Subtitle));
    }

    [Fact]
    public async Task APersonNoLongerACandidateKeepsShowingWhileSharedWith()
    {
        var (vm, _) = Open([Cand(11, "Ann", "adult")], [$$"""{"profileId":"{{Id(13)}}","name":"Moved","kind":"adult","access":"read"}"""]);
        await vm.AppearAsync();
        Assert.Equal(["Ann", "Moved"], vm.People.Select(p => p.Title));
        Assert.Equal(PlaylistShareAccess.Read, vm.People[1].Access);
    }

    [Fact]
    public async Task ChangingAProfilesAccessCreatesReplacesAndDeletesItsShare()
    {
        var (vm, server) = Open([Cand(11, "Ann", "adult")]);
        server.Json("POST", $"{Base}/{{id}}/shares", $$"""{"profileId":"{{Id(11)}}","access":"read"}""", 201)
            .Json("PUT", $"{Base}/{{id}}/shares/{{id}}", $$"""{"profileId":"{{Id(11)}}","access":"write"}""")
            .Json("DELETE", $"{Base}/{{id}}/shares/{{id}}", "", 204);
        await vm.AppearAsync();
        await vm.SetAccessAsync(vm.People[0], PlaylistShareAccess.Read);
        var made = JsonDocument.Parse(Assert.Single(server.Sent("POST", $"{Base}/{{id}}/shares")).Body!).RootElement;
        Assert.Equal((Id(11), "read"), (made.GetProperty("profileId").GetString(), made.GetProperty("access").GetString()));
        Assert.Equal("Can view", vm.People[0].AccessLabel);

        await vm.SetAccessAsync(vm.People[0], PlaylistShareAccess.Write);
        var put = Assert.Single(server.Sent("PUT", $"{Base}/{{id}}/shares/{{id}}"));
        Assert.Contains(Id(11), put.Path);
        Assert.Equal("write", JsonDocument.Parse(put.Body!).RootElement.GetProperty("access").GetString());
        Assert.Equal(PlaylistShareAccess.Write, vm.People[0].Access);

        await vm.SetAccessAsync(vm.People[0], null);
        Assert.Contains(Id(11), Assert.Single(server.Sent("DELETE", $"{Base}/{{id}}/shares/{{id}}")).Path);
        Assert.Equal((null, "Not shared"), (vm.People[0].Access, vm.People[0].AccessLabel));
    }

    [Fact]
    public async Task ChangingAHouseholdsAccessUsesTheHouseholdEndpoints()
    {
        var (vm, server) = Open([]);
        server.Json("POST", $"{Base}/{{id}}/household-shares", $$"""{"householdId":"{{Id(2)}}","access":"read"}""", 201)
            .Json("DELETE", $"{Base}/{{id}}/household-shares/{{id}}", "", 204);
        await vm.AppearAsync();
        await vm.SetAccessAsync(vm.Households[0], PlaylistShareAccess.Read);
        var made = JsonDocument.Parse(Assert.Single(server.Sent("POST", $"{Base}/{{id}}/household-shares")).Body!).RootElement;
        Assert.Equal((Id(2), "read"), (made.GetProperty("householdId").GetString(), made.GetProperty("access").GetString()));
        Assert.Equal("Can view", vm.Households[0].AccessLabel);
        await vm.SetAccessAsync(vm.Households[0], null);
        Assert.Single(server.Sent("DELETE", $"{Base}/{{id}}/household-shares/{{id}}"));
        Assert.Null(vm.Households[0].Access);
    }

    [Fact]
    public async Task ARefusedChangeLeavesTheAccessAsItWasAndSaysWhy()
    {
        var (vm, server) = Open([Cand(11, "Ann", "adult")]);
        server.On("POST", $"{Base}/{{id}}/shares", _ => FakeServer.Refusal(403, "forbidden", "Only the owner shares a playlist."));
        await vm.AppearAsync();
        await vm.SetAccessAsync(vm.People[0], PlaylistShareAccess.Read);
        Assert.Equal(("Only the owner shares a playlist.", null), (vm.ChangeError, vm.People[0].Access));
        await vm.SetAccessAsync(vm.People[0], null);
        Assert.Single(server.Sent("POST", $"{Base}/{{id}}/shares"));
    }
}
