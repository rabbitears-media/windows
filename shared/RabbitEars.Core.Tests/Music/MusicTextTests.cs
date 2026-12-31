using RabbitEars.Api.Models;
using RabbitEars.Core.Music;

namespace RabbitEars.Core.Tests.Music;

public class MusicTextTests
{
    [Theory]
    [InlineData(10, 2_520_000, "10 songs · 42m")]
    [InlineData(1, 29_000, "1 song")]
    [InlineData(12, 3_870_000, "12 songs · 1h 5m")]
    public void Songs(int count, long ms, string expected) => Assert.Equal(expected, MusicText.Songs(count, ms));

    [Theory]
    [InlineData(1210, 1210, false, "1,210 albums")]
    [InlineData(38, 1210, true, "38 of 1,210 albums")]
    [InlineData(1, 1, false, "1 album")]
    [InlineData(0, 1, true, "0 of 1 album")]
    public void Count(int shown, int total, bool filtered, string expected) =>
        Assert.Equal(expected, MusicText.Count(shown, total, "album", filtered));

    [Theory]
    [InlineData("flac", "FLAC")]
    [InlineData("pcm_s16le", "PCM")]
    public void Codec(string name, string expected) => Assert.Equal(expected, MusicText.Codec(name));

    [Theory]
    [InlineData(2_116_400L, "2,116 kb/s")]
    [InlineData(255_500L, "256 kb/s")]
    public void Kilobits(long bps, string expected) => Assert.Equal(expected, MusicText.Kilobits(bps));

    [Theory]
    [InlineData(44_100, "44.1 kHz")]
    [InlineData(48_000, "48 kHz")]
    public void Kilohertz(int hz, string expected) => Assert.Equal(expected, MusicText.Kilohertz(hz));

    [Fact]
    public void FileDetailsLeaveOutWhatTheServerDoesNotKnow()
    {
        var groups = MusicText.AudioDetails(new AudioDetails
        {
            Source = new AudioSource { Codec = "flac", Lossless = true, SampleRateHz = 44_100, BitDepth = 16, Channels = 2, SizeBytes = 38_400_000 },
            Delivered = new AudioDelivered { Verdict = Verdict.Audio_transcode, Codec = "aac", Bitrate = 256_000, Lossless = false },
        });
        Assert.Equal(["Source", "Delivered"], groups.Select(g => g.Title));
        Assert.Equal(
            [new("Format", "FLAC", "Lossless"), new("Sample rate", "44.1 kHz"), new("Bit depth", "16-bit"), new("Channels", "Stereo"), new("Size", "38.4 MB")],
            groups[0].Rows);
        Assert.Equal(
            [new("Playback", "Audio transcode", Tone: AudioTone.Caution), new("Codec", "AAC"), new("Bitrate", "256 kb/s")],
            groups[1].Rows);
    }

    [Fact]
    public void AnEmptyGroupIsLeftOut()
    {
        var groups = MusicText.AudioDetails(new AudioDetails
        {
            Source = new AudioSource { Lossless = false },
            Delivered = new AudioDelivered { Verdict = Verdict.Direct_play, Codec = "mp3" },
        });
        var only = Assert.Single(groups);
        Assert.Equal(new AudioDetailRow("Playback", "Direct play", Tone: AudioTone.Success), only.Rows[0]);
    }
}
