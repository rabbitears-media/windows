using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Tests.Sync;

public class FractionalIndexTests
{
    [Theory]
    [InlineData(null, null, "a0")]
    [InlineData("a0", null, "a1")]
    [InlineData(null, "a0", "Zz")]
    [InlineData("a0", "a1", "a0V")]
    [InlineData("a0V", "a1", "a0l")]
    public void KeysFollowTheReferenceVectors(string? lower, string? upper, string expected) =>
        Assert.Equal(expected, FractionalIndex.Key(lower, upper));

    [Fact]
    public void ManyKeysAreAscendingAndBetweenTheirBounds()
    {
        var keys = FractionalIndex.Keys("a0", "a1", 7);
        Assert.Equal(7, keys.Count);
        Assert.Equal(keys.Order(StringComparer.Ordinal), keys);
        Assert.All(keys, k => Assert.True(string.CompareOrdinal(k, "a0") > 0 && string.CompareOrdinal(k, "a1") < 0));
    }

    [Fact]
    public void BoundsEqualAreRefused() =>
        Assert.Throws<FractionalIndexException>(() => FractionalIndex.Key("a1", "a1"));
}
