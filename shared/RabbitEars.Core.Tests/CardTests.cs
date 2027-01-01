namespace RabbitEars.Core.Tests;

public class CardTests
{
    private static Card Of(string title, string? subtitle) => new("k", title, subtitle, null, CardShape.Poster, 0, new HomeRoute());

    [Fact]
    public void ACardIsSpokenAsItsTitleThenItsSubtitle()
    {
        Assert.Equal("Safety Last!, 1h 14m · 1923", Of("Safety Last!", "1h 14m · 1923").ToString());
        Assert.Equal("Movies, Now: Jaws, Next: Alien", Of("Movies", "Now: Jaws\nNext: Alien").ToString());
    }

    [Fact]
    public void ACardWithoutASubtitleIsSpokenAsItsTitle()
    {
        Assert.Equal("Safety Last!", Of("Safety Last!", null).ToString());
        Assert.Equal("Safety Last!", Of("Safety Last!", "").ToString());
    }
}
