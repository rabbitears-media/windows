namespace RabbitEars.Core.Tests.Sync;

/// <summary>
/// People are read only through the views that filter them by account_visible: only the sync
/// writer touches the tables beneath them, as the server's docs/memory.md requires of every client.
/// </summary>
public class PeopleVisibilityTests
{
    private static IEnumerable<(string File, string Text)> Sources()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Repository", "Core");
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)));
    }

    [Fact]
    public void OnlyThePeopleFiltersNameTheTablesBeneathThem() =>
        Assert.Equal(["Sync/ReplicaPeople.cs"], Sources().Where(s => s.Text.Contains("unfiltered_", StringComparison.Ordinal)).Select(s => s.File));

    [Fact]
    public void OnlyTheSyncWriterWritesThroughThePrivateNames() =>
        Assert.Equal(["Sync/SyncEngine.cs"], Sources().Where(s => s.Text.Contains("ReplicaPeople.Stored(", StringComparison.Ordinal)).Select(s => s.File));
}
