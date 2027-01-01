namespace RabbitEars.Core.Tests;

public class BackFocusTests
{
    private static Card Tile(string key, int step = 0) => new(key, key, null, null, CardShape.Poster, step, new ItemRoute(Guid.NewGuid()));

    private static FocusPlace On(object item, int index) => new(0, BackFocus.KeyOf(item), index, []);

    [Fact]
    public void TheTileThatOpenedTheScreenIsFoundWhereverItMovedAndHoweverItsProgressChanged()
    {
        var place = On(Tile("b"), 1);
        Assert.Equal(2, BackFocus.IndexIn([Tile("new"), Tile("a"), Tile("b", step: 40)], place));
    }

    [Fact]
    public void ARowThatIsGoneLeavesFocusInItsPlaceOrOnTheLastOfAShorterList()
    {
        Assert.Equal(1, BackFocus.IndexIn([Tile("a"), Tile("c"), Tile("d")], On(Tile("b"), 1)));
        Assert.Equal(0, BackFocus.IndexIn([Tile("a")], On(Tile("b"), 3)));
        Assert.Null(BackFocus.IndexIn([], On(Tile("b"), 0)));
    }

    [Fact]
    public void RowsWithoutACardKeyMatchByValue()
    {
        var place = On(new ShelfRow("Seasons", 2), 0);
        Assert.Equal(1, BackFocus.IndexIn([new ShelfRow("Seasons", 1), new ShelfRow("Seasons", 2)], place));
    }

    [Fact]
    public void EachScreenGetsItsOwnPlaceBackOnce()
    {
        var memory = new BackFocus();
        var first = new Screen();
        var second = new Screen();
        var place = On(Tile("a"), 0);
        memory.Remember(first, place);
        Assert.Null(memory.Take(second));
        Assert.Same(place, memory.Take(first));
        Assert.Null(memory.Take(first));
    }

    private sealed record ShelfRow(string Title, int Number);

    private sealed class Screen : ScreenViewModel
    {
        protected override Task LoadAsync(CancellationToken cancel) => Task.CompletedTask;
    }
}
