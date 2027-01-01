namespace RabbitEars.Core.Playback;

/// <summary>Where focus starts as a TV player's Quality or Subtitles list opens: the choice in effect, else the first that can be picked.</summary>
public static class PlayerMenus
{
    public static int Start(IReadOnlyList<QualityOption> options)
    {
        var chosen = options.ToList().FindIndex(o => o.Selected && !o.Blocked);
        return chosen >= 0 ? chosen : Math.Max(0, options.ToList().FindIndex(o => !o.Blocked));
    }

    public static int Start(IReadOnlyList<TrackOption> options) => Math.Max(0, options.ToList().FindIndex(o => o.Selected));
}
