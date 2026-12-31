using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace RabbitEars.Core.Tests;

public class CollectionsTests
{
    private sealed record Row(int Id, string Title);

    [Fact]
    public void PatchTouchesOnlyWhatDiffers()
    {
        var a = new Row(1, "A");
        var b = new Row(2, "B");
        var target = new ObservableCollection<Row> { a, b, new(3, "C") };
        var changes = new List<NotifyCollectionChangedAction>();
        target.CollectionChanged += (_, e) => changes.Add(e.Action);
        target.Patch([new Row(2, "B"), new Row(4, "D"), new Row(1, "A2")], r => r.Id);
        Assert.Equal([new Row(2, "B"), new Row(4, "D"), new Row(1, "A2")], target);
        Assert.Same(b, target[0]);
        Assert.Equal(
            [NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Move, NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Replace],
            changes);
    }

    [Fact]
    public void PatchOfTheSameItemsChangesNothing()
    {
        var target = new ObservableCollection<Row> { new(1, "A"), new(2, "B") };
        var changed = false;
        target.CollectionChanged += (_, _) => changed = true;
        target.Patch([new Row(1, "A"), new Row(2, "B")], r => r.Id);
        Assert.False(changed);
    }
}
