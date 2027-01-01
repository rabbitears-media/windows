using RabbitEars.Core.Playback;

namespace RabbitEars.Core.Tests.Playback;

public class PlayerMenusTests
{
    private static QualityOption Rung(string key, bool selected = false, bool blocked = false) =>
        new(key, QualityChoice.Auto, key, "", "", selected, blocked, false);

    private static TrackOption Track(string key, bool selected = false) => new(key, null, key, null, selected);

    [Fact]
    public void QualityStartsOnTheChoiceInEffectElseTheFirstThatCanBePicked()
    {
        Assert.Equal(2, PlayerMenus.Start([Rung("a"), Rung("b"), Rung("c", selected: true)]));
        Assert.Equal(1, PlayerMenus.Start([Rung("a", blocked: true), Rung("b"), Rung("c", selected: true, blocked: true)]));
        Assert.Equal(0, PlayerMenus.Start(Array.Empty<QualityOption>()));
    }

    [Fact]
    public void SubtitlesStartOnTheChoiceInEffectElseTheFirst()
    {
        Assert.Equal(1, PlayerMenus.Start([Track("off"), Track("eng", selected: true)]));
        Assert.Equal(0, PlayerMenus.Start([Track("off"), Track("eng")]));
    }
}
