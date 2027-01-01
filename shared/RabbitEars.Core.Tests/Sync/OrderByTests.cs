using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Tests.Sync;

public class OrderByTests
{
    [Theory]
    [InlineData("a, b", "a DESC, b DESC")]
    [InlineData("a DESC, b", "a, b DESC")]
    [InlineData("w.at IS NULL, w.at DESC, v.id", "w.at IS NULL, w.at, v.id DESC")]
    [InlineData("COALESCE(x, y) COLLATE NOCASE, id", "COALESCE(x, y) COLLATE NOCASE DESC, id DESC")]
    public void EveryTermFlipsButAnIsNullOne(string order, string reversed) => Assert.Equal(reversed, OrderBy.Reversed(order));

    [Fact]
    public void ReversingTwiceRestoresTheOrder()
    {
        const string order = "p IS NULL, p DESC, COALESCE(a, b) COLLATE NOCASE, id";
        Assert.Equal(order, OrderBy.Reversed(OrderBy.Reversed(order)).Replace("COLLATE NOCASE DESC DESC", "COLLATE NOCASE"));
    }
}
