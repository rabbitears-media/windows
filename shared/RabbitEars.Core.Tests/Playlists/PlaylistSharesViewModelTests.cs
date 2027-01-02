using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.StationKit;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Playlists;

public class PlaylistSharesViewModelTests
{
    private static readonly Guid Home = Guid.Parse("01a2d45c-70bf-77c6-84a8-c577af02c58a");

    private static readonly Guid Ann = Guid.Parse("01a2cbfa-7100-7000-8000-000000000011");

    private static string Cand(Guid id, string name, string kind, Guid? household = null) =>
        $$"""{"profileId":"{{id}}","name":"{{name}}","kind":"{{kind}}","householdId":"{{household ?? Home}}","color":"#336699"}""";

    private sealed record Rig(PlaylistSharesViewModel Vm, SignedIn SignedIn, FakeServer Server, Guid List);

    /// <summary>The admin's playlist, shared as the seed says; the candidates and households are what the server still answers.</summary>
    private static async Task<Rig> Open(string[] candidates, Action<Microsoft.Data.Sqlite.SqliteConnection, Guid>? seed = null, string[]? households = null)
    {
        var server = new FakeServer()
            .Json("GET", $"/profiles/{Admin}/share-households", $$"""{"items":[{{string.Join(',', households ?? [$$"""{"id":"{{Home}}","name":"Home","profiles":3}"""])}}]}""")
            .Paged($"/profiles/{Admin}/share-candidates", candidates);
        var signedIn = server.SignIn(AdultMe());
        var list = Guid.Empty;
        await WriteAsync(signedIn, (db, _) =>
        {
            db.Execute("INSERT INTO account_card (id, name, kind, color, household_id) VALUES (?1, 'Ann', 'adult', '#336699', ?2)", Ann, Home);
            db.Execute("INSERT INTO account_visible (profile_id, account_id) VALUES (?1, ?2)", Admin, Ann);
            list = SeedList(db, "Weekend");
            seed?.Invoke(db, list);
        });
        return new(new PlaylistSharesViewModel(signedIn, list, "Weekend"), signedIn, server, list);
    }

    private static Task<List<(Guid, string)>> Shares(Rig rig, string table, string column) =>
        rig.SignedIn.Sync.Replica.ReadAsync(db => db.Rows($"SELECT {column}, access FROM {table} WHERE playlist_id = ?1", r => (ReplicaRows.Id(r, column)!.Value, r.GetString(1)), rig.List));

    [Fact]
    public async Task EveryoneItMayGoToIsListedWithTheAccessTheyHaveAndWhatTheyMayBeGiven()
    {
        var rig = await Open([Cand(Ann, "Ann", "adult"), Cand(Kid, "Kit", "kid")], (db, list) =>
        {
            SeedShare(db, list, Ann, "write");
            db.Execute("INSERT INTO playlist_household_share (playlist_id, household_id, access, created_at) VALUES (?1, ?2, 'read', 1)", list, Home);
        });

        await rig.Vm.AppearAsync();

        Assert.Equal("Share “Weekend”", rig.Vm.Title);
        var (ann, kit) = (rig.Vm.People[0], rig.Vm.People[1]);
        Assert.Equal(("Ann", PlaylistShareAccess.Write, "Can edit", "A", "#336699", null), (ann.Title, ann.Access, ann.AccessLabel, ann.Initial, ann.Color, ann.Subtitle));
        Assert.Equal(["Not shared", "Can view", "Can edit"], ann.Choices.Select(c => c.Label));
        Assert.Equal(("Kid", "Not shared"), (kit.Subtitle, kit.AccessLabel));
        Assert.Equal(["Not shared", "Can view"], kit.Choices.Select(c => c.Label));
        var home = Assert.Single(rig.Vm.Households);
        Assert.Equal(("Home", "3 profiles", true, PlaylistShareAccess.Read), (home.Title, home.Subtitle, home.IsHousehold, home.Access));
    }

    [Fact]
    public async Task ProfilesNameTheirHouseholdOnlyWhenTheOwnerIsInSeveral()
    {
        var cabin = Guid.Parse("01a2cbfa-7100-7000-8000-000000000003");
        var rig = await Open([Cand(Ann, "Ann", "adult"), Cand(Kid, "Kit", "kid", cabin)],
            households: [$$"""{"id":"{{Home}}","name":"Home","profiles":3}""", $$"""{"id":"{{cabin}}","name":"Cabin","profiles":2}"""]);
        await rig.Vm.AppearAsync();
        Assert.Equal(["Home", "Cabin · Kid"], rig.Vm.People.Select(p => p.Subtitle));
    }

    [Fact]
    public async Task APersonNoLongerACandidateKeepsShowingWhileSharedWith()
    {
        var rig = await Open([Cand(Kid, "Kit", "kid")], (db, list) => SeedShare(db, list, Ann, "read"));
        await rig.Vm.AppearAsync();
        Assert.Equal(["Kit", "Ann"], rig.Vm.People.Select(p => p.Title));
        Assert.Equal(PlaylistShareAccess.Read, rig.Vm.People[1].Access);
    }

    [Fact]
    public async Task TheSharesShowEvenWhenTheServerCannotSayWhoElseItGoesTo()
    {
        var rig = await Open([], (db, list) => SeedShare(db, list, Ann, "write"));
        rig.Server.On("GET", $"/profiles/{Admin}/share-households", _ => FakeServer.Refusal(503, "unavailable", "Away."));
        await rig.Vm.AppearAsync();
        Assert.Equal("Ann", Assert.Single(rig.Vm.People).Title);
        Assert.Equal(PlaylistShareAccess.Write, rig.Vm.People[0].Access);
        Assert.Equal(("Away.", null), (rig.Vm.ChangeError, rig.Vm.Error));

        rig.Server.Unreachable = true;
        await rig.Vm.ReloadAsync();
        Assert.Equal("Ann", Assert.Single(rig.Vm.People).Title);
        Assert.Equal(("Can’t reach that server.", null), (rig.Vm.ChangeError, rig.Vm.Error));
    }

    [Fact]
    public async Task ChangingAProfilesAccessCreatesReplacesAndDeletesItsShare()
    {
        var rig = await Open([Cand(Ann, "Ann", "adult")]);
        await rig.Vm.AppearAsync();

        await rig.Vm.SetAccessAsync(rig.Vm.People[0], PlaylistShareAccess.Read);
        Assert.Equal([(Ann, "read")], await Shares(rig, "playlist_share", "account_id"));
        Assert.Equal("Can view", rig.Vm.People[0].AccessLabel);

        await rig.Vm.SetAccessAsync(rig.Vm.People[0], PlaylistShareAccess.Write);
        Assert.Equal([(Ann, "write")], await Shares(rig, "playlist_share", "account_id"));
        Assert.Equal(PlaylistShareAccess.Write, rig.Vm.People[0].Access);

        await rig.Vm.SetAccessAsync(rig.Vm.People[0], null);
        Assert.Empty(await Shares(rig, "playlist_share", "account_id"));
        Assert.Equal((null, "Not shared"), (rig.Vm.People[0].Access, rig.Vm.People[0].AccessLabel));

        await rig.SignedIn.Sync.Queue.FlushAsync();
        var sent = rig.Server.Sent("POST", "/sync/actions").SelectMany(s => s.Json.GetProperty("actions").EnumerateArray()).ToList();
        Assert.Equal(["createPlaylistShare", "replacePlaylistShare", "deletePlaylistShare"], sent.Select(a => a.GetProperty("operationId").GetString()));
        Assert.All(sent.Skip(1), a => Assert.Contains(Ann.ToString(), a.GetProperty("path").GetString()));
        var made = JsonDocument.Parse(sent[0].GetProperty("body").GetRawText()).RootElement;
        Assert.Equal((Ann.ToString(), "read"), (made.GetProperty("profileId").GetString(), made.GetProperty("access").GetString()));
    }

    [Fact]
    public async Task ChangingAHouseholdsAccessUsesTheHouseholdOperations()
    {
        var rig = await Open([]);
        await rig.Vm.AppearAsync();

        await rig.Vm.SetAccessAsync(rig.Vm.Households[0], PlaylistShareAccess.Read);
        Assert.Equal([(Home, "read")], await Shares(rig, "playlist_household_share", "household_id"));
        Assert.Equal("Can view", rig.Vm.Households[0].AccessLabel);
        await rig.Vm.SetAccessAsync(rig.Vm.Households[0], null);

        Assert.Empty(await Shares(rig, "playlist_household_share", "household_id"));
        Assert.Null(rig.Vm.Households[0].Access);
        await rig.SignedIn.Sync.Queue.FlushAsync();
        var sent = rig.Server.Sent("POST", "/sync/actions").SelectMany(s => s.Json.GetProperty("actions").EnumerateArray()).ToList();
        Assert.Equal(["createPlaylistHouseholdShare", "deletePlaylistHouseholdShare"], sent.Select(a => a.GetProperty("operationId").GetString()));
        Assert.Contains($"/household-shares/{Home}", sent[1].GetProperty("path").GetString());
    }
}
