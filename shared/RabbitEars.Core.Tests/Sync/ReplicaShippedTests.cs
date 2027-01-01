using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Tests.Sync;

public class ReplicaShippedTests
{
    [Fact]
    public void ThePinnedShapeIsTheRecordedSnapshots()
    {
        using var db = Sql.Connect(SyncKit.Snapshot("current"), readOnly: true);
        var shipped = db.Rows("SELECT name FROM sqlite_schema WHERE type IN ('table', 'view') ORDER BY name", r => r.GetString(0))
            .Select(name => string.Join(" ", [name, .. db.Rows("SELECT name FROM pragma_table_info(?1)", r => r.GetString(0), name)]));
        Assert.True(string.Join("\n", shipped) == ReplicaShipped.Schema.TrimEnd('\n'),
            "ReplicaShipped.cs is not the shape of Contract/current/snapshot.sqlite: run `python3 -I scripts/replica-schema.py shared/RabbitEars.Core.Tests/Contract/current/snapshot.sqlite`.");
    }
}
