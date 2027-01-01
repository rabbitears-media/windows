using Microsoft.Data.Sqlite;

namespace RabbitEars.Core.Sync;

/// <summary>The replica's one read Requests makes: which library items a profile may open.</summary>
internal static class RequestRows
{
    /// <summary>The ids among ids the profile may open, each decided by a correlated lookup, never a scan of the library.</summary>
    internal static HashSet<Guid> Openable(SqliteConnection db, Guid profile, IReadOnlyCollection<Guid> ids) =>
        ids.Count == 0
            ? []
            : [.. db.Rows($"SELECT i.id FROM item i WHERE {ReplicaRows.InIds("i.id", "?2")} AND {ReplicaRows.Seen("i.id")}",
                r => ReplicaRows.Id(r, "id"), profile, ReplicaRows.Json(ids)).OfType<Guid>()];
}
