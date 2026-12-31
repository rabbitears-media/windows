using System.Globalization;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Music;

public enum AudioTone { Plain, Success, Caution }

/// <summary>One fact on a song's file details panel. Tag is a short tag drawn before the value, such as "Lossless".</summary>
public sealed record AudioDetailRow(string Label, string Value, string? Tag = null, AudioTone Tone = AudioTone.Plain);

public sealed record AudioDetailGroup(string Title, IReadOnlyList<AudioDetailRow> Rows);

/// <summary>What the music screens say of songs, albums and their files.</summary>
public static class MusicText
{
    /// <summary>A song count and total length: "10 songs · 42m".</summary>
    public static string Songs(int count, long durationMs) =>
        Words.Join(Words.Count(count, "song"), TimeText.Runtime((int)((durationMs + 30_000) / 60_000)));

    /// <summary>
    /// A list's count above it: "1,210 albums", or "38 of 1,210 albums" while filtered, "200+ of
    /// 1,210 videos" while more of the filtered list is to come.
    /// </summary>
    public static string Count(int shown, int total, string noun, bool filtered, bool more = false)
    {
        var all = total == 1 ? $"1 {noun}" : $"{Thousands(total)} {noun}s";
        return filtered ? $"{Thousands(shown)}{(more ? "+" : "")} of {all}" : all;
    }

    /// <summary>An ffprobe codec name as listeners know it: flac is FLAC, pcm_s16le is PCM.</summary>
    public static string Codec(string name) => name.Split('_')[0].ToUpperInvariant();

    /// <summary>A song's length, "4:05"; "" when unknown.</summary>
    public static string Length(long? durationMs) => durationMs is { } ms ? TimeText.Clock(ms / 1000.0) : "";

    /// <summary>
    /// The file details panel: the file on the server, then what reaches this device. Facts the
    /// server does not know are left out, and so is a group left empty.
    /// </summary>
    public static IReadOnlyList<AudioDetailGroup> AudioDetails(AudioDetails audio)
    {
        var source = audio.Source;
        var delivered = audio.Delivered;
        AudioDetailRow?[] sourceRows =
        [
            source?.Codec is { } codec ? new("Format", Codec(codec), source.Lossless == true ? "Lossless" : null) : null,
            source?.Bitrate is { } bitrate ? new("Bitrate", Kilobits(bitrate)) : null,
            source?.SampleRateHz is { } hertz ? new("Sample rate", Kilohertz(hertz)) : null,
            source?.BitDepth is { } depth ? new("Bit depth", $"{depth}-bit") : null,
            source?.Channels is { } channels ? new("Channels", Channels(channels)) : null,
            source?.SizeBytes is { } size ? new("Size", MediaText.FileSize(size)) : null,
        ];
        AudioDetailRow?[] deliveredRows =
        [
            delivered?.Verdict is { } verdict
                ? new("Playback", VerdictName(verdict), Tone: verdict is Verdict.Direct_play or Verdict.Remux ? AudioTone.Success : AudioTone.Caution)
                : null,
            delivered?.Codec is { } deliveredCodec ? new("Codec", Codec(deliveredCodec)) : null,
            delivered?.Bitrate is { } deliveredBitrate ? new("Bitrate", Kilobits(deliveredBitrate)) : null,
        ];
        return new[] { new AudioDetailGroup("Source", Rows(sourceRows)), new AudioDetailGroup("Delivered", Rows(deliveredRows)) }
            .Where(g => g.Rows.Count > 0).ToList();
    }

    private static List<AudioDetailRow> Rows(AudioDetailRow?[] rows) => [.. rows.OfType<AudioDetailRow>()];

    /// <summary>"2,116 kb/s": audio rates read in whole kilobits, never megabits.</summary>
    internal static string Kilobits(long bitsPerSecond) => $"{Thousands((long)Math.Round(bitsPerSecond / 1000.0, MidpointRounding.AwayFromZero))} kb/s";

    internal static string Kilohertz(int hertz) => $"{(hertz / 1000.0).ToString("0.#", CultureInfo.InvariantCulture)} kHz";

    internal static string Channels(int count) => count switch
    {
        1 => "Mono",
        2 => "Stereo",
        _ => $"{count} channels",
    };

    private static string VerdictName(Verdict verdict) => verdict switch
    {
        Api.Models.Verdict.Direct_play => "Direct play",
        Api.Models.Verdict.Remux => "Remux",
        Api.Models.Verdict.Audio_transcode => "Audio transcode",
        _ => "Transcode",
    };

    private static string Thousands(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
}
