using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

/// <summary>
/// What Home lays the server's answer over: the ids the profile may open, its watch states of
/// them, and its Home rows in its order; null settings for a profile the replica lacks.
/// </summary>
internal sealed record HomeLocal(IReadOnlySet<Guid> Open, IReadOnlyDictionary<Guid, WatchState> States, IReadOnlyList<HomeSetting>? Settings);

/// <summary>A kind of Home's rows as the profile places it, by its wire name.</summary>
internal sealed record HomeSetting(string Kind, bool Enabled);

/// <summary>The replica's reads for Home, binding the profile at ?1.</summary>
internal static class HomeRows
{
    /// <summary>Home's own order of the kinds after Continue watching, which a kind the profile placed none of follows, shown.</summary>
    private static readonly string[] Kinds = ["next_up", "on_now", "occasion", "recently_added", "new_videos"];

    /// <summary>The items and videos of ids the profile may open, their watch states, and its rows' settings.</summary>
    internal static HomeLocal Read(SqliteConnection db, Guid profile, IReadOnlyCollection<Guid> ids) => new(
        db.Rows($"SELECT i.id FROM item i WHERE {ReplicaRows.InIds("i.id", "?2")} AND {ReplicaRows.Seen("i.id")}",
            r => ReplicaRows.Id(r, "id")!.Value, profile, ReplicaRows.Json(ids)).ToHashSet(),
        ReplicaRows.WatchStates(db, profile, ids).Where(s => s.ItemId is not null).ToDictionary(s => s.ItemId!.Value),
        Settings(db, profile));

    /// <summary>
    /// Every kind in the profile's order: those it placed by position, then each it placed none of,
    /// shown, in Home's own order; null for a profile the replica does not have.
    /// </summary>
    internal static List<HomeSetting>? Settings(SqliteConnection db, Guid profile)
    {
        if (db.Long("SELECT 1 FROM account WHERE id = ?1", profile) is null) return null;
        var placed = db.Rows("SELECT kind, position, enabled FROM home_row WHERE account_id = ?1",
            r => (Kind: r.GetString(0), Position: r.GetInt64(1), Enabled: r.GetInt64(2) == 1), profile);
        var unplaced = Kinds.Select((kind, rank) => (Kind: kind, Position: 100L + rank, Enabled: true)).Where(k => placed.All(p => p.Kind != k.Kind));
        return [.. placed.Concat(unplaced).OrderBy(s => s.Position).ThenBy(s => s.Kind, StringComparer.Ordinal).Select(s => new HomeSetting(s.Kind, s.Enabled))];
    }
}
