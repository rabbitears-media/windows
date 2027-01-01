using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Stations;

namespace RabbitEars.Core.Sync;

/// <summary>
/// Station writes, each applied to the replica as the server stores it and queued for replay. The
/// programs, loop and rating the server makes as it schedules arrive by sync.
/// </summary>
public static class StationActions
{
    /// <summary>
    /// createStation of a station on a playlist of its own, ownPlaylist: the playlist, the station, its
    /// days and ranges. input names the kind and gives each range an id.
    /// </summary>
    public static Task CreateStationAsync(this ActionQueue queue, Guid id, Guid ownPlaylist, StationInput input, Guid profileId)
    {
        input.Id = id;
        input.OwnPlaylistId = ownPlaylist;
        input.PlaylistId = null;
        var kind = input.Kind ?? throw new UnsendableActionException("a station kind");
        var (days, times) = Schedule(input);
        return queue.ActAsync(profileId, "createStation", _ => queue.Api.Stations.ToPostRequestInformation(input),
            [ActionQueue.Touch("playlist", ownPlaylist), ActionQueue.Touch("station", id), .. Touching(id, days, times.Select(t => t.Id))],
            (db, at) =>
            {
                var ms = at.ToUnixTimeMilliseconds();
                db.Execute("""
                    INSERT INTO playlist (id, account_id, owner_id, name, kind, created_at, modified_at, created_by, modified_by, station_owned)
                    VALUES (?1, ?2, ?2, ?3, ?4, ?5, ?5, ?2, ?2, 1)
                    """, ownPlaylist, profileId, input.Name, kind.ToString().ToLowerInvariant(), ms);
                db.Execute("""
                    INSERT INTO station (id, account_id, owner_id, playlist_id, name, shuffled, visibility, created_at, modified_at,
                        created_by, modified_by, timing, household_id, owner_household_id)
                    VALUES (?1, ?2, ?2, ?3, ?4, ?5, ?6, ?7, ?7, ?2, ?2, ?8,
                        (SELECT household_id FROM account WHERE id = ?2), (SELECT household_id FROM account WHERE id = ?2))
                    """, id, profileId, ownPlaylist, input.Name, input.Order == StationOrder.Random,
                    input.Visibility?.ToString().ToLowerInvariant() ?? "private", ms,
                    StationText.TimingName(input.Timing ?? StationEditViewModel.DefaultTiming(kind)));
                Write(db, id, days, times);
            });
    }

    /// <summary>
    /// replaceStation: the station and its days and ranges as the server rewrites them, stored being
    /// the station as it stood, whose days and ranges go. A visibility or timing the input leaves out stays.
    /// </summary>
    public static Task ReplaceStationAsync(this ActionQueue queue, Guid id, StationInput input, Station? stored, Guid profileId)
    {
        input.Id = null;
        input.OwnPlaylistId = null;
        var (days, times) = Schedule(input);
        var kept = times.Select(t => t.Id).ToHashSet();
        var oldDays = (stored?.Days ?? []).OfType<Weekday>().Select(d => Array.IndexOf(StationRows.Weekdays, d));
        var oldTimes = (stored?.Times ?? []).Select(t => t.Id).OfType<Guid>().Where(t => !kept.Contains(t));
        return queue.ActAsync(profileId, "replaceStation", _ => queue.Api.Stations[id].ToPutRequestInformation(input),
            [ActionQueue.Touch("station", id), .. Touching(id, days.Union(oldDays).Order(), kept.Concat(oldTimes))],
            (db, at) =>
            {
                db.Execute("""
                    UPDATE station SET name = ?2, shuffled = ?3, visibility = COALESCE(?4, visibility), timing = COALESCE(?5, timing),
                        modified_at = ?6, modified_by = ?7
                    WHERE id = ?1
                    """, id, input.Name, input.Order == StationOrder.Random, input.Visibility?.ToString().ToLowerInvariant(),
                    input.Timing is { } timing ? StationText.TimingName(timing) : null, at.ToUnixTimeMilliseconds(), profileId);
                db.Execute("DELETE FROM station_day WHERE station_id = ?1", id);
                db.Execute("DELETE FROM station_time WHERE station_id = ?1", id);
                Write(db, id, days, times);
            });
    }

    /// <summary>deleteStation: only the station row goes at once; its days, ranges, programs and own playlist go by catch-up tombstones, no read reaching them without it.</summary>
    public static Task DeleteStationAsync(this ActionQueue queue, Guid id, Guid profileId) =>
        queue.ActAsync(profileId, "deleteStation", _ => queue.Api.Stations[id].ToDeleteRequestInformation(),
            [ActionQueue.Touch("station", id)], (db, _) => db.Execute("DELETE FROM station WHERE id = ?1", id));

    /// <summary>rescheduleStation: only the server builds a schedule, so nothing changes here; the new programs arrive by sync.</summary>
    public static Task RescheduleStationAsync(this ActionQueue queue, Guid id, Guid profileId) =>
        queue.ActAsync(profileId, "rescheduleStation", _ => queue.Api.Stations[id].Reschedule.ToPostRequestInformation(),
            [ActionQueue.Touch("station", id)], (_, _) => { });

    /// <summary>The input's days as time.Weekday numbers, once each, and its ranges in minutes; a range without an id is a caller's bug.</summary>
    private static (List<int> Days, List<(Guid Id, int From, int To)> Times) Schedule(StationInput input) =>
        ([.. (input.Days ?? []).OfType<Weekday>().Select(d => Array.IndexOf(StationRows.Weekdays, d)).Distinct().Order()],
            [.. (input.Times ?? []).Select(t => (t.Id ?? throw new UnsendableActionException("a range id"), Clock.Minutes(t.From ?? ""), Clock.Minutes(t.To ?? "")))]);

    private static IEnumerable<SyncTouched> Touching(Guid station, IEnumerable<int> days, IEnumerable<Guid> times) =>
        days.Select(d => ActionQueue.Touch("station_day", station, d)).Concat(times.Select(t => ActionQueue.Touch("station_time", t)));

    private static void Write(SqliteConnection db, Guid station, List<int> days, List<(Guid Id, int From, int To)> times)
    {
        foreach (var day in days) db.Execute("INSERT INTO station_day (station_id, weekday) VALUES (?1, ?2)", station, day);
        foreach (var (id, from, to) in times)
            db.Execute("INSERT INTO station_time (id, station_id, from_minute, to_minute) VALUES (?1, ?2, ?3, ?4)", id, station, from, to);
    }
}
