using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;

namespace RabbitEars.Core.Tests.Playback;

public class PlaybackRulesTests
{
    private static readonly DecoderSupport Plain = new(false, false, false, false, false);

    [Fact]
    public void TheXboxDecodesH264To1080pAndAPcTo4K()
    {
        var xbox = Capabilities.Snapshot(Plain, new DeviceFacts(ClientName.Xbox, 3840, 2160), true, QualityChoice.Auto);
        var pc = Capabilities.Snapshot(Plain, new DeviceFacts(ClientName.Windows, 2560, 1440), false, QualityChoice.Rung(8_000_000));
        Assert.Equal((1920, 1080), (xbox.Decoder!.VideoCodecs![0].MaxWidth, xbox.Decoder.VideoCodecs[0].MaxHeight));
        Assert.Equal((3840, 2160), (pc.Decoder!.VideoCodecs![0].MaxWidth, pc.Decoder.VideoCodecs[0].MaxHeight));
        Assert.Equal(["h264"], pc.Decoder.VideoCodecs.Select(v => v.Codec));
        Assert.Equal(["aac", "mp3"], pc.Decoder.AudioCodecs!);
        Assert.Equal([SegmentFormat.Ts], pc.Decoder.SegmentFormats!.Select(f => f!.Value));
        Assert.Equal(["webvtt", "srt"], pc.Decoder.SubtitleFormats!);
        Assert.True(xbox.Network!.DiscoveredLocally);
        Assert.Equal((false, 8_000_000L), (pc.Network!.Auto, pc.Network.MaxBitrate));
    }

    [Fact]
    public void HevcAndMoreAudioAreOfferedOnlyWhereADecoderWasFound()
    {
        var snapshot = Capabilities.Snapshot(new DecoderSupport(true, true, true, false, true), new DeviceFacts(ClientName.Windows, 3840, 2160, Hdr: true), true, QualityChoice.Auto);
        var hevc = snapshot.Decoder!.VideoCodecs![1];
        Assert.Equal("hevc", hevc.Codec);
        Assert.Equal([HdrFormat.Hdr10], hevc.HdrFormats!.Select(f => f!.Value));
        Assert.Equal(["aac", "mp3", "ac3", "eac3", "flac"], snapshot.Decoder.AudioCodecs!);
        Assert.Equal([HdrFormat.Hdr10], snapshot.Display!.HdrFormats!.Select(f => f!.Value));
    }

    private static PlaybackStream Stream(bool away = false, bool auto = false, Verdict verdict = Verdict.Direct_play) => new()
    {
        Away = away,
        Auto = auto,
        Negotiated = new Negotiated { Width = 3840, Height = 1606, Bitrate = 38_000_000, Verdict = verdict, HdrFormat = HdrFormat.Hdr10 },
        Rungs =
        [
            new Rung { Width = 3840, Height = 1606, Bitrate = 38_000_000, Verdict = Verdict.Direct_play },
            new Rung { Width = 1920, Height = 804, Bitrate = 8_000_000, Verdict = Verdict.Video_transcode },
        ],
    };

    [Fact]
    public void AtHomeTheMenuHasNoAutoAndAnUnpickedQualityIsOriginal()
    {
        var options = Quality.Options(Stream(), QualityChoice.Auto, null);
        Assert.Equal(["Original", "1080p"], options.Select(o => o.Name));
        Assert.True(options[0].Selected);
        Assert.Equal("Direct play", options[0].Trailing);
        Assert.StartsWith("4K HDR · ", options[0].Detail);
        Assert.Equal("4K HDR · Direct play · 38 Mb/s", Quality.Pill(Stream(), null));
    }

    [Fact]
    public void AwayAutoLeadsAndThePillFollowsTheVariantPlaying()
    {
        var stream = Stream(away: true, auto: true, verdict: Verdict.Video_transcode);
        var options = Quality.Options(stream, QualityChoice.Auto, (720, 3_000_000));
        Assert.Equal("Auto", options[0].Name);
        Assert.Equal("Now 720p · adjusts to your connection", options[0].Detail);
        Assert.True(options[0].DividerAfter);
        Assert.Equal("720p · Auto · 3 Mb/s", Quality.Pill(stream, (720, 3_000_000)));
    }

    [Fact]
    public void ChaptersNeedTwoAndPreviousRestartsAChapterMoreThanThreeSecondsIn()
    {
        Assert.Empty(new Chapters([new Chapter { StartMs = 0, Title = "Only" }]).Rows);
        var chapters = new Chapters([new Chapter { StartMs = 600_000 }, new Chapter { StartMs = 0, Title = " Opening " }]);
        Assert.Equal(["1 · Opening", "Chapter 2"], chapters.Rows.Select(r => r.Label));
        Assert.Equal(600_000, chapters.Previous(604_000));
        Assert.Equal(0, chapters.Previous(602_000));
        Assert.Null(chapters.Previous(2_000));
        Assert.Null(chapters.Next(700_000));
    }

    [Fact]
    public void AChapterStepGoesAChapterOrThirtySecondsWithoutChapters()
    {
        var chapters = new Chapters([new Chapter { StartMs = 0 }, new Chapter { StartMs = 600_000 }]);
        Assert.Equal(600_000, chapters.Step(90_000, forward: true));
        Assert.Equal(0, chapters.Step(601_000, forward: false));
        Assert.Null(chapters.Step(700_000, forward: true));
        Assert.Equal(120_000, Chapters.None.Step(90_000, forward: true));
        Assert.Equal(60_000, Chapters.None.Step(90_000, forward: false));
        Assert.Equal(0, Chapters.None.Step(10_000, forward: false));
    }
}
