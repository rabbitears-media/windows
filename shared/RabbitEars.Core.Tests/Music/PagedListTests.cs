using RabbitEars.Core.Music;

namespace RabbitEars.Core.Tests.Music;

public class PagedListTests
{
    private readonly PagedList<string> list = new(s => s);

    /// <summary>A listing of rows in pages of two, its answers recorded by offset.</summary>
    private static Func<int, CancellationToken, Task<ListPage<string>>> Listing(string[] rows, List<int>? asked = null, int? total = null) =>
        (offset, _) =>
        {
            asked?.Add(offset);
            var page = rows.Skip(offset).Take(2).ToList();
            return Task.FromResult(new ListPage<string>(page, offset + 2 < rows.Length ? offset + 2 : null, total));
        };

    [Fact]
    public async Task PagesAppendUntilTheLastAndARefreshRereadsWhatShowsInPlace()
    {
        var asked = new List<int>();
        string[] rows = ["a", "b", "c", "d", "e"];
        await list.StartAsync(Listing(rows, asked, 5), CancellationToken.None);
        Assert.Equal(["a", "b"], list.Items);
        Assert.True(list.HasMore);
        Assert.Equal(5, list.Count);
        await list.LoadMoreAsync();
        Assert.Equal(["a", "b", "c", "d"], list.Items);

        rows[1] = "b2";
        await list.RefreshAsync(CancellationToken.None);
        Assert.Equal(["a", "b2", "c", "d"], list.Items);
        Assert.Equal([0, 2, 0, 2], asked);
        Assert.True(list.HasMore);

        await list.LoadAllAsync(CancellationToken.None);
        Assert.Equal(["a", "b2", "c", "d", "e"], list.Items);
        Assert.False(list.HasMore);
        await list.LoadMoreAsync();
        Assert.Equal(5, asked.Count);
    }

    [Fact]
    public async Task ARowThatShiftedIntoTheNextPageShowsOnce()
    {
        await list.StartAsync((offset, _) => Task.FromResult(offset == 0
            ? new ListPage<string>(["a", "b"], 2)
            : new ListPage<string>(["b", "c"], null)), CancellationToken.None);
        await list.LoadMoreAsync();
        Assert.Equal(["a", "b", "c"], list.Items);
        Assert.Equal(3, list.Count);
    }

    [Fact]
    public async Task AnAnswerForAListingSinceReplacedIsDropped()
    {
        var slow = new TaskCompletionSource<ListPage<string>>();
        await list.StartAsync((offset, _) => offset == 0 ? Task.FromResult(new ListPage<string>(["old"], 1)) : slow.Task, CancellationToken.None);
        var more = list.LoadMoreAsync();
        await list.StartAsync(Listing(["new"]), CancellationToken.None);
        slow.SetResult(new ListPage<string>(["stale"], null));
        await more;
        Assert.Equal(["new"], list.Items);
        Assert.False(list.HasMore);
    }

    [Fact]
    public async Task AFailedPageSaysWhyAndTheNextCallTriesItAgain()
    {
        var fail = true;
        await list.StartAsync((offset, _) => offset == 0
            ? Task.FromResult(new ListPage<string>(["a"], 1))
            : fail ? throw new HttpRequestException("down") : Task.FromResult(new ListPage<string>(["b"], null)), CancellationToken.None);
        await list.LoadMoreAsync();
        Assert.Equal("The server didn’t answer. Check your connection and try again.", list.Error);
        Assert.True(list.HasMore);
        fail = false;
        await list.LoadMoreAsync();
        Assert.Null(list.Error);
        Assert.Equal(["a", "b"], list.Items);
    }

    [Fact]
    public async Task AListReadsItsNextPageAsAPagedListOfTheViewDoes()
    {
        IPaged paged = list;
        await list.StartAsync(Listing(["a", "b", "c"]), CancellationToken.None);
        Assert.True(paged.HasMore);
        await paged.LoadMoreAsync();
        Assert.Equal(["a", "b", "c"], list.Items);
        Assert.False(paged.HasMore);
    }

    [Fact]
    public async Task APageThatDoesNotMoveForwardEndsTheListing()
    {
        var asked = 0;
        await list.StartAsync((offset, _) =>
        {
            asked++;
            return Task.FromResult(new ListPage<string>([$"row{offset}"], offset == 0 ? 2 : 2));
        }, CancellationToken.None);
        await list.LoadAllAsync(CancellationToken.None);
        Assert.Equal(["row0", "row2"], list.Items);
        Assert.False(list.HasMore);
        Assert.Equal(2, asked);
    }
}
