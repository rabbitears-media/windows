using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Sync;
using RabbitEars.Core.Tests.Session;
using static RabbitEars.Core.Tests.Stations.StationKit;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>The station writes: each applied to the replica and queued as the request the server replays.</summary>
public class StationActionsTests
{
    private static readonly ManualTime Time = new(new DateTimeOffset(2027, 1, 3, 0, 0, 0, TimeSpan.Zero));
    private static readonly DateTimeOffset Now = Time.GetUtcNow();

    private static ActionQueue Queue(Replica replica) =>
        new(replica, new FakeServer().Connect(), null, null, () => Task.Delay(Timeout.Infinite), Time);

    private static Task<Station?> Get(Replica replica, Guid id) =>
        replica.ReadAsync(db => StationRows.Get(db, Admin, id, Now, TimeZoneInfo.Utc));

    [Fact]
    public async Task CreatingAStationWritesItAndItsPlaylistAndQueuesTheRequest()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var heard = Heard(replica);
        var (id, playlist, range) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var input = new StationInput
        {
            Name = "Frights",
            Kind = PlaylistKind.Tv,
            Order = StationOrder.Random,
            Timing = StationTiming.Half_hour,
            Days = [Weekday.Saturday, Weekday.Monday, Weekday.Saturday],
            Times = [new StationTimeRange { Id = range, From = "22:00", To = "02:00" }],
        };

        await Queue(replica).CreateStationAsync(id, playlist, input, Admin);

        var station = (await Get(replica, id))!;
        Assert.Equal(("Frights", PlaylistKind.Tv, StationOrder.Random, StationVisibility.Private, StationTiming.Half_hour, true, playlist),
            (station.Name, station.Kind, station.Order, station.Visibility, station.Timing, station.Mine, station.PlaylistId));
        Assert.Equal([Weekday.Monday, Weekday.Saturday], station.Days);
        Assert.Equal([(range, "22:00", "02:00")], station.Times!.Select(t => (t.Id!.Value, t.From, t.To)));
        Assert.Equal(1, await replica.ReadAsync(db => db.Long("SELECT station_owned FROM playlist WHERE id = ?1", playlist)));

        var (operation, method, path, body) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("createStation", "POST", "/stations"), (operation, method, path));
        using var json = JsonDocument.Parse(body!);
        Assert.Equal((id, playlist, "Frights", "tv"), (json.RootElement.GetProperty("id").GetGuid(), json.RootElement.GetProperty("ownPlaylistId").GetGuid(),
            json.RootElement.GetProperty("name").GetString(), json.RootElement.GetProperty("kind").GetString()));
        Assert.Equal([$"playlist {playlist}", $"station {id}", $"station_day {id} 1", $"station_day {id} 6", $"station_time {range}"],
            Touched(scratch.Folder).Select(t => t.ToLowerInvariant()));
        Assert.Equal([ReplicaGroup.Playlists, ReplicaGroup.Stations], heard.Select(c => c.Group));
        Assert.True(heard.Single(c => c.Group == ReplicaGroup.Stations).Names("station", new RowKey(id)));
    }

    [Fact]
    public async Task ANewStationWithoutTimingTakesTheKindsDefault()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var (movies, music) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var queue = Queue(replica);

        await queue.CreateStationAsync(movies, Guid.CreateVersion7(), new StationInput { Name = "A", Kind = PlaylistKind.Movies }, Admin);
        await queue.CreateStationAsync(music, Guid.CreateVersion7(), new StationInput { Name = "B", Kind = PlaylistKind.Music }, Admin);

        Assert.Equal((StationTiming.Hour, StationTiming.Continuous), ((await Get(replica, movies))!.Timing!.Value, (await Get(replica, music))!.Timing!.Value));
    }

    [Fact]
    public async Task ReplacingAStationRewritesItsDaysAndRangesAndKeepsWhatTheInputLeavesOut()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        Guid id = default;
        var (kept, dropped, added) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await replica.WriteAsync(db =>
        {
            var changes = new ReplicaChanges();
            id = Station(db, changes, "Old", visibility: "household", timing: "half_hour");
            db.Execute("INSERT INTO station_day VALUES (?1, 6), (?1, 1)", id);
            db.Execute("INSERT INTO station_time VALUES (?1, ?3, 540, 600), (?2, ?3, 1320, 120)", kept, dropped, id);
            return (0, changes);
        });
        var stored = (await Get(replica, id))!;
        var heard = Heard(replica);
        var input = new StationInput
        {
            Name = "New",
            Days = [Weekday.Tuesday, Weekday.Monday],
            Times = [new StationTimeRange { Id = kept, From = "09:00", To = "10:00" }, new StationTimeRange { Id = added, From = "12:30", To = "13:00" }],
        };

        await Queue(replica).ReplaceStationAsync(id, input, stored, Admin);

        var station = (await Get(replica, id))!;
        Assert.Equal(("New", StationVisibility.Household, StationTiming.Half_hour, StationOrder.Playlist), (station.Name, station.Visibility, station.Timing, station.Order));
        Assert.Equal([Weekday.Monday, Weekday.Tuesday], station.Days);
        Assert.Equal([(kept, "09:00", "10:00"), (added, "12:30", "13:00")], station.Times!.OrderBy(t => t.From).Select(t => (t.Id!.Value, t.From, t.To)));
        var (operation, method, path, body) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("replaceStation", "PUT", $"/stations/{id}"), (operation, method, path));
        using var json = JsonDocument.Parse(body!);
        Assert.False(json.RootElement.TryGetProperty("id", out _));
        Assert.Equal(new[] { "station " + id, $"station_day {id} 1", $"station_day {id} 2", $"station_day {id} 6", $"station_time {kept}", $"station_time {added}", $"station_time {dropped}" }.Order(),
            Touched(scratch.Folder).Select(t => t.ToLowerInvariant()).Order());
        Assert.Equal(ReplicaGroup.Stations, Assert.Single(heard).Group);
    }

    [Fact]
    public async Task DeletingAStationRemovesItAtOnceAndQueuesTheDelete()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        Guid id = default;
        await replica.WriteAsync(db => { var changes = new ReplicaChanges(); id = Station(db, changes, "Gone"); return (0, changes); });

        await Queue(replica).DeleteStationAsync(id, Admin);

        Assert.Null(await Get(replica, id));
        var (operation, method, path, _) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("deleteStation", "DELETE", $"/stations/{id}"), (operation, method, path));
        Assert.Equal([$"station {id}"], Touched(scratch.Folder).Select(t => t.ToLowerInvariant()));
    }

    [Fact]
    public async Task ReschedulingQueuesTheRequestAndChangesNothingHere()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        Guid id = default;
        await replica.WriteAsync(db => { var changes = new ReplicaChanges(); id = Station(db, changes, "Same"); return (0, changes); });

        await Queue(replica).RescheduleStationAsync(id, Admin);

        Assert.Equal("Same", (await Get(replica, id))!.Name);
        var (operation, method, path, _) = Assert.Single(Queued(scratch.Folder));
        Assert.Equal(("rescheduleStation", "POST", $"/stations/{id}/reschedule"), (operation, method, path));
    }

    [Fact]
    public async Task TheFourOperationsGoToTheServerInOneBatchAsItReplaysThem()
    {
        using var scratch = new Scratch();
        using var replica = Adopted(scratch.Folder);
        replica.Viewer = Admin;
        var server = new FakeServer();
        var queue = new ActionQueue(replica, server.Connect(), null, null, () => Task.Delay(Timeout.Infinite), Time);
        var (id, playlist) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var input = new StationInput { Name = "A", Kind = PlaylistKind.Movies, Days = [], Times = [] };

        await queue.CreateStationAsync(id, playlist, input, Admin);
        await queue.ReplaceStationAsync(id, new StationInput { Name = "B", Days = [], Times = [] }, null, Admin);
        await queue.RescheduleStationAsync(id, Admin);
        await queue.DeleteStationAsync(id, Admin);
        var result = await queue.FlushAsync();

        Assert.Equal(FlushResult.Done, result);
        var sent = Assert.Single(server.Sent("POST", "/sync/actions"));
        Assert.Equal(["createStation", "replaceStation", "rescheduleStation", "deleteStation"],
            sent.Json.GetProperty("actions").EnumerateArray().Select(a => a.GetProperty("operationId").GetString()));
        Assert.Empty(Queued(scratch.Folder));
    }
}
