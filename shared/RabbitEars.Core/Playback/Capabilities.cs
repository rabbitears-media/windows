using RabbitEars.Api.Models;

namespace RabbitEars.Core.Playback;

/// <summary>
/// Which app plays, and the screen and audio output the picture plays on, as the app reads them: the display in
/// physical pixels and its refresh rate, whether it shows HDR, and the speaker channels.
/// </summary>
public sealed record DeviceFacts(ClientName Client, int Width, int Height, double RefreshRate = 60, bool Hdr = false, int AudioChannels = 2);

/// <summary>What the viewer asked for: Auto, Original (no cap), or a rung's bitrate as the cap.</summary>
public readonly record struct QualityChoice(bool IsAuto, long? MaxBitrate)
{
    public static readonly QualityChoice Auto = new(true, null);
    public static readonly QualityChoice Original = new(false, null);

    public static QualityChoice Rung(long bitrate) => new(false, bitrate);
}

/// <summary>
/// The capability snapshot every play request carries. Windows' AdaptiveMediaSource does not play
/// fMP4 HLS (EXT-X-MAP), so HLS comes as MPEG-TS; text subtitles come as WebVTT or SRT sidecars.
/// </summary>
internal static class Capabilities
{
    public static CapabilitySnapshot Snapshot(DecoderSupport decoders, DeviceFacts device, bool local, QualityChoice quality) => new()
    {
        Decoder = Decoder(decoders, device),
        Display = new DisplayCapabilities
        {
            Width = Math.Max(1, device.Width),
            Height = Math.Max(1, device.Height),
            RefreshRate = device.RefreshRate > 0 ? device.RefreshRate : 60,
            HdrFormats = device.Hdr ? [HdrFormat.Hdr10] : [],
        },
        AudioRoute = new AudioRouteCapabilities { Channels = Math.Clamp(device.AudioChannels, 1, 16), PassthroughCodecs = [] },
        Network = Network(local, quality),
    };

    /// <param name="local">The server's address is on this network, which stands in for local discovery.</param>
    public static NetworkPathCapabilities Network(bool local, QualityChoice quality) => new()
    {
        DiscoveredLocally = local,
        // shortcut: metered, low data and VPN are not read from Windows; read them once a player on such a path is seen to stall.
        Metered = false,
        LowData = false,
        Vpn = false,
        Auto = quality.IsAuto,
        MaxBitrate = quality.IsAuto ? null : quality.MaxBitrate,
    };

    private static DecoderCapabilities Decoder(DecoderSupport decoders, DeviceFacts device)
    {
        // The Xbox decodes H.264 to 1080p; a PC's GPU to 4K.
        var xbox = device.Client == ClientName.Xbox;
        List<VideoDecoder> video =
        [
            new()
            {
                Codec = "h264",
                Profiles = ["Baseline", "Constrained Baseline", "Main", "High"],
                MaxLevel = 52,
                Hardware = true,
                MaxWidth = xbox ? 1920 : 3840,
                MaxHeight = xbox ? 1080 : 2160,
                MaxFrameRate = 60,
                MaxBitDepth = 8,
                HdrFormats = [],
            },
        ];
        if (decoders.Hevc)
            video.Add(new VideoDecoder
            {
                Codec = "hevc",
                Profiles = ["Main", "Main 10"],
                MaxLevel = 153,
                Hardware = true,
                MaxWidth = 3840,
                MaxHeight = 2160,
                MaxFrameRate = 60,
                MaxBitDepth = 10,
                HdrFormats = device.Hdr ? [HdrFormat.Hdr10] : [],
            });
        List<string> audio = ["aac", "mp3"];
        if (decoders.Ac3) audio.Add("ac3");
        if (decoders.Eac3) audio.Add("eac3");
        if (decoders.Opus) audio.Add("opus");
        if (decoders.Flac) audio.Add("flac");
        return new DecoderCapabilities
        {
            Protocols = [StreamProtocol.Http, StreamProtocol.Hls],
            Containers = ["mp4", "mov", "mkv"],
            VideoCodecs = video,
            AudioCodecs = audio,
            SubtitleFormats = ["webvtt", "srt"],
            SegmentFormats = [SegmentFormat.Ts],
        };
    }
}
