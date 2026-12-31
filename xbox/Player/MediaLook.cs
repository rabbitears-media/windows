using RabbitEars.Core.Music;
using RabbitEars.Core.YouTube;
using Windows.UI.Xaml;

namespace RabbitEars.Xbox;

/// <summary>What the Xbox player, music and YouTube pages bind that view models hold only as state, for x:Bind functions.</summary>
public static class MediaLook
{
    /// <summary>Shown once the first load has succeeded.</summary>
    public static Visibility Ready(bool loading, string? error) => loading || error is not null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Shown once the first load has succeeded and found nothing.</summary>
    public static Visibility Empty(bool loading, string? error, int count) =>
        !loading && error is null && count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public static bool Not(bool value) => !value;

    /// <summary>Either is under way: the spinner shows.</summary>
    public static Visibility Either(bool one, bool other) => one || other ? Visibility.Visible : Visibility.Collapsed;

    public static int MusicTabIndex(MusicTab tab) => (int)tab;

    public static int YouTubeTabIndex(YouTubeTab tab) => (int)tab;

    /// <summary>Shown while the tab at index is the one picked.</summary>
    public static Visibility OnMusicTab(MusicTab tab, int index) => (int)tab == index ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility OnYouTubeTab(YouTubeTab tab, int index) => (int)tab == index ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The quality pill's words: "Adjusting…" while a change is under way.</summary>
    public static string Pill(bool adjusting, string pill) => adjusting ? "Adjusting…" : pill;

    /// <summary>The video player's controls give way to the handoff prompt, a failure and the Up next card.</summary>
    public static Visibility PlayerControls(string? failure, string? handoff, bool upNext) =>
        failure is null && handoff is null && !upNext ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The station player's controls give way to its identity screen and a failure.</summary>
    public static Visibility StationControls(bool offAir, string? failure) =>
        !offAir && failure is null ? Visibility.Visible : Visibility.Collapsed;

    public static string PlayGlyph(bool playing) => playing ? "\uE769" : "\uE768";

    public static string RepeatGlyph(RepeatMode repeat) => repeat == RepeatMode.One ? "\uE8ED" : "\uE8EE";

    /// <summary>A toggle that is on reads in full; off it is dimmed.</summary>
    public static double On(bool on) => on ? 1 : 0.45;

    public static double Repeating(RepeatMode repeat) => On(repeat != RepeatMode.Off);
}
