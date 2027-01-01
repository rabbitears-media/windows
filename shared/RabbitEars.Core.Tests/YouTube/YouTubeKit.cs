using RabbitEars.Core.Tests.Music;
using RabbitEars.Core.Tests.Session;

namespace RabbitEars.Core.Tests.YouTube;

/// <summary>The YouTube rows of <see cref="MusicKit"/> over a clock standing at Dec 31, 2026, noon UTC.</summary>
internal static class YouTubeKit
{
    public static async Task<(MusicRig Rig, ManualTime Time)> Rig()
    {
        var time = new ManualTime();
        var rig = new MusicRig(time);
        await rig.SeedAsync();
        return (rig, time);
    }
}
