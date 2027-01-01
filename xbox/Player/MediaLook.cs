using RabbitEars.Core.Music;
using RabbitEars.Core.YouTube;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace RabbitEars.Xbox;

/// <summary>What the Xbox player, music and YouTube pages bind that view models hold only as state, for x:Bind functions.</summary>
public static class MediaLook
{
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

    /// <summary>The seek track: the scrub's target while one is under way, else the position.</summary>
    public static double Track(double position, double target, bool scrubbing) => scrubbing ? target : position;

    /// <summary>A scrub badge in amber, else in the text color.</summary>
    public static Brush Badge(bool amber) => (Brush)Application.Current.Resources[amber ? "GoldBrush" : "TextBrush"];

    /// <summary>A chapter card's start time, in amber on the chapter playing.</summary>
    public static Brush ChapterTime(bool playing) => (Brush)Application.Current.Resources[playing ? "GoldBrush" : "SubtleTextBrush"];

    /// <summary>A seek preview frame, decoded at a chapter card's width.</summary>
    public static ImageSource? Frame(Uri? frame) => frame is null ? null : new BitmapImage(frame) { DecodePixelWidth = 320 };

    public static string PlayGlyph(bool playing) => playing ? "\uE769" : "\uE768";

    public static string RepeatGlyph(RepeatMode repeat) => repeat == RepeatMode.One ? "\uE8ED" : "\uE8EE";

    /// <summary>A toggle that is on reads in full; off it is dimmed.</summary>
    public static double On(bool on) => on ? 1 : 0.45;

    public static double Repeating(RepeatMode repeat) => On(repeat != RepeatMode.Off);
}
