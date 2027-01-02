using RabbitEars.Api.Models;

namespace RabbitEars.Core.Browse;

/// <summary>The verbs of a Play that starts, continues or restarts a run: a show's or season's, a video playlist's or a collection's.</summary>
public static class RunWords
{
    public const string Start = "Start", Continue = "Continue", Rewatch = "Rewatch";

    public static string Of(PlayButtonState? state) => state switch
    {
        PlayButtonState.None_watched => Start,
        PlayButtonState.All_watched => Rewatch,
        _ => Continue,
    };

    /// <summary>A playlist's or collection's: Continue with an active run, else by how many of its total rows are watched.</summary>
    public static string Of(bool active, int total, int watched) =>
        active ? Continue : watched <= 0 ? Start : watched < total ? Continue : Rewatch;

    /// <summary>The state of a playlist's or collection's button, as PlayButton names them.</summary>
    public static PlayButtonState State(bool active, int total, int watched) =>
        active ? PlayButtonState.Active_run : watched <= 0 ? PlayButtonState.None_watched : watched < total ? PlayButtonState.Partly_watched : PlayButtonState.All_watched;
}
