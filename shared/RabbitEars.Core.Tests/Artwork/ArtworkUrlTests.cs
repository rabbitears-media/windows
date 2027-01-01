using RabbitEars.Core.Artwork;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Tests.Artwork;

public class ArtworkUrlTests
{
    private const string Poster = "/api/v2/artwork/posters/abc_1.jpg";
    private static readonly ServerFeatures Sized = new([ServerFeatures.ArtworkWidth]);

    [Theory]
    [InlineData(1, 185)]
    [InlineData(185, 185)]
    [InlineData(186, 342)]
    [InlineData(342, 342)]
    [InlineData(343, 780)]
    [InlineData(780, 780)]
    public void AsksForTheNarrowestCopyThatFills(int pixels, int width) =>
        Assert.Equal($"{Poster}?width={width}", ArtworkUrl.At(Poster, pixels, Sized));

    [Theory]
    [InlineData(781)]
    [InlineData(4000)]
    [InlineData(0)]
    [InlineData(-5)]
    public void AsksForTheImageItselfPastTheWidestCopyOrWithoutASize(int pixels) =>
        Assert.Equal(Poster, ArtworkUrl.At(Poster, pixels, Sized));

    [Fact]
    public void AsksForNoWidthOfAServerThatDoesNotListIt()
    {
        Assert.Equal(Poster, ArtworkUrl.At(Poster, 200, ServerFeatures.None));
        Assert.Equal(Poster, ArtworkUrl.At(Poster, 200, new ServerFeatures([ServerFeatures.WatchStateFilters])));
    }

    [Theory]
    [InlineData("https://img.example.com/x.jpg")]
    [InlineData("/api/v2/artwork/posters/abc_1.jpg?width=185")]
    public void LeavesAnAddressThatIsNotGetArtworksAlone(string url) =>
        Assert.Equal(url, ArtworkUrl.At(url, 200, Sized));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void HasNoUrlForNone(string? url) => Assert.Null(ArtworkUrl.At(url, 200, Sized));
}
