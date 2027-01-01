using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Tests.Format;

public class MediaTextTests
{
    [Theory]
    [InlineData(3840, 2160, "4K")]
    [InlineData(3200, 100, "4K")]
    [InlineData(100, 2000, "4K")]
    [InlineData(1920, 804, "1080p")]
    [InlineData(1599, 1000, "1080p")]
    [InlineData(1280, 720, "720p")]
    [InlineData(1200, 0, "720p")]
    [InlineData(720, 480, "SD")]
    [InlineData(0, 0, "SD")]
    public void BandsAFilesQuality(int width, int height, string quality) => Assert.Equal(quality, MediaText.Quality(width, height));

    [Theory]
    [InlineData(0L, "0 kb/s")]
    [InlineData(640_000L, "640 kb/s")]
    [InlineData(999_999L, "999 kb/s")]
    [InlineData(8_000_000L, "8 Mb/s")]
    [InlineData(8_500_000L, "8.5 Mb/s")]
    [InlineData(9_960_000L, "10.0 Mb/s")]
    [InlineData(10_400_000L, "10 Mb/s")]
    [InlineData(38_000_000L, "38 Mb/s")]
    public void FormatsABitrate(long bps, string text) => Assert.Equal(text, MediaText.Bitrate(bps));

    [Theory]
    [InlineData(-1L, "0 bytes")]
    [InlineData(0L, "0 bytes")]
    [InlineData(1L, "1 byte")]
    [InlineData(999L, "999 bytes")]
    [InlineData(1_000L, "1 KB")]
    [InlineData(512_400L, "512 KB")]
    [InlineData(999_400L, "999 KB")]
    [InlineData(999_600L, "1 MB")]
    [InlineData(38_400_000L, "38.4 MB")]
    [InlineData(2_000_000L, "2 MB")]
    [InlineData(2_854_000_000L, "2.85 GB")]
    [InlineData(1_000_000_000L, "1 GB")]
    [InlineData(1_500_000_000_000L, "1.5 TB")]
    public void FormatsAFileSize(long bytes, string text) => Assert.Equal(text, MediaText.FileSize(bytes));

    [Fact]
    public void NamesAFileAndItsSize()
    {
        Assert.Equal("Dune.mkv · 38.4 MB", MediaText.FileLine("/movies/Dune/Dune.mkv", 38_400_000));
        Assert.Equal("Dune.mkv · 38.4 MB", MediaText.FileLine(@"D:\movies\Dune.mkv", 38_400_000));
        Assert.Equal("Dune.mkv", MediaText.FileLine("Dune.mkv", null));
        Assert.Equal("38.4 MB", MediaText.FileLine(null, 38_400_000));
        Assert.Equal("", MediaText.FileLine(null, null));
    }

    private static Track Video(int? w = 3840, int? h = 2160, HdrFormat? hdr = null, string? codec = "hevc") =>
        new() { Kind = TrackKind.Video, Width = w, Height = h, HdrFormat = hdr, Codec = codec };

    [Fact]
    public void LinesVideo()
    {
        Assert.Equal("4K HDR10 · HEVC · 38 Mb/s", MediaText.VideoLine(Video(hdr: HdrFormat.Hdr10), 38_000_000));
        Assert.Equal("4K Dolby Vision · HEVC", MediaText.VideoLine(Video(hdr: HdrFormat.Dolby_vision), null));
        Assert.Equal("1080p HDR10+ · H264", MediaText.VideoLine(Video(1920, 1080, HdrFormat.Hdr10plus, "h264"), null));
        Assert.Equal("720p HLG", MediaText.VideoLine(Video(1280, 720, HdrFormat.Hlg, null), null));
        Assert.Equal("SD", MediaText.VideoLine(Video(null, null, null, null), null));
        Assert.Equal("", MediaText.VideoLine(null, 1));
    }

    private static Track Audio(string? language, int? channels, string? codec = "eac3") =>
        new() { Kind = TrackKind.Audio, Language = language, Channels = channels, Codec = codec };

    private static Track Sub(string? language, string? title = null, bool forced = false) =>
        new() { Kind = TrackKind.Subtitle, Language = language, Title = title, Forced = forced };

    [Fact]
    public void LabelsAudio()
    {
        Assert.Equal("English · 5.1", MediaText.TrackLabel(Audio("eng", 6)));
        Assert.Equal("Japanese · Stereo", MediaText.TrackLabel(Audio("ja", 2)));
        Assert.Equal("French · 4 ch", MediaText.TrackLabel(Audio("fr-CA", 4)));
        Assert.Equal("5.1", MediaText.TrackLabel(Audio(null, 6)));
        Assert.Equal("5.1", MediaText.TrackLabel(Audio("und", 6)));
        Assert.Equal("English · EAC3", MediaText.TrackLabel(Audio("en", null)));
    }

    [Fact]
    public void LabelsSubtitles()
    {
        Assert.Equal("English", MediaText.TrackLabel(Sub("en")));
        Assert.Equal("English SDH", MediaText.TrackLabel(Sub("en", "SDH")));
        Assert.Equal("English SDH", MediaText.TrackLabel(Sub("en", "English SDH")));
        Assert.Equal("Spanish (forced)", MediaText.TrackLabel(Sub("spa", forced: true)));
        Assert.Equal("Unknown", MediaText.TrackLabel(Sub(null)));
    }

    [Fact]
    public void ListsEverySubtitleForThreeOrFewer()
    {
        Assert.Equal("", MediaText.SubtitleLine([]));
        Assert.Equal("", MediaText.SubtitleLine([Audio("en", 2)]));
        Assert.Equal("English, French, German", MediaText.SubtitleLine([Sub("en"), Sub("fr"), Sub("de")]));
        Assert.Equal("English, French", MediaText.SubtitleLine([Sub("en"), Sub("fr"), Sub("eng"), Audio("de", 2)]));
    }

    [Fact]
    public void CollapsesFourOrMoreSubtitles()
    {
        Assert.Equal("English, English SDH, +2 other languages",
            MediaText.SubtitleLine([Sub("en"), Sub("en", "SDH"), Sub("fr"), Sub("de"), Sub("fr")]));
        Assert.Equal("English, English (forced), +1 other language",
            MediaText.SubtitleLine([Sub("en"), Sub("eng", forced: true), Sub("fr"), Sub("fr", "SDH")]));
        Assert.Equal("English, English SDH", MediaText.SubtitleLine([Sub("en"), Sub("eng"), Sub("en-US", "SDH"), Sub("en")]));
        Assert.Equal("3 languages", MediaText.SubtitleLine([Sub("fr"), Sub("de"), Sub("es"), Sub("fr", "SDH")]));
        Assert.Equal("French, French SDH, French (forced), French CC", MediaText.SubtitleLine([Sub("fr"), Sub("fr", "SDH"), Sub("fr", forced: true), Sub("fr", "CC")]));
    }

    [Fact]
    public void PicksTheDefaultAudioElseTheFirst()
    {
        var first = Audio("en", 2);
        var chosen = Audio("fr", 6);
        chosen.IsDefault = true;
        Assert.Same(chosen, MediaText.DefaultAudio([Sub("en"), first, chosen]));
        Assert.Same(first, MediaText.DefaultAudio([Sub("en"), first, Audio("fr", 6)]));
        Assert.Null(MediaText.DefaultAudio([Sub("en")]));
    }

    private static MediaFile File(Track[] tracks, long? size = 2_854_000_000, long? bitrate = 38_000_000) =>
        new() { Tracks = [.. tracks], SizeBytes = size, Bitrate = bitrate };

    [Fact]
    public void LinesWhatAFilePlaysAs()
    {
        var atmos = Audio("eng", 8, "eac3");
        atmos.Profile = "Dolby Digital Plus + Dolby Atmos";
        Assert.Equal("4K · HDR10 · English · 7.1 · Atmos · English, French",
            MediaText.FormatLine(File([Video(hdr: HdrFormat.Hdr10), atmos, Sub("en"), Sub("fr"), Sub("eng", "SDH")])));
        Assert.Equal("1080p · English · 5.1", MediaText.FormatLine(File([Video(1920, 1080), Audio("eng", 6)])));
        Assert.Equal("English · Stereo", MediaText.FormatLine(File([Video(null, null), Audio("eng", 2)])));
        Assert.Equal("", MediaText.FormatLine(File([])));
        Assert.Equal("", MediaText.FormatLine(null));
    }

    [Fact]
    public void PartsOfTheFormatLineEachHaveTheirGlyphAndAtmosEndsTheAudio()
    {
        var atmos = Audio("eng", 8, "eac3");
        atmos.Profile = "Dolby Digital Plus + Dolby Atmos";
        Assert.Equal(
            [new("\uE7F4", "4K"), new("\uE706", "HDR10"), new("\uE767", "English · 7.1 · Atmos"), new("\uE7F0", "English, French")],
            MediaText.FormatParts(File([Video(hdr: HdrFormat.Hdr10), atmos, Sub("en"), Sub("fr"), Sub("eng", "SDH")])));
        Assert.Equal([new("\uE767", "English · Stereo")], MediaText.FormatParts(File([Video(null, null), Audio("eng", 2)])));
        Assert.Empty(MediaText.FormatParts(null));
    }

    [Fact]
    public void LinesPlayabilityAsOnThisDevice()
    {
        Assert.Equal("Direct play on this device", MediaText.Playability(Verdict.Direct_play));
        Assert.Equal("Remux on this device", MediaText.Playability(Verdict.Remux));
        Assert.Equal("Transcode on this device", MediaText.Playability(Verdict.Video_transcode));
        Assert.Equal("", MediaText.Playability(null));
    }

    [Fact]
    public void ListsTheDetailsInOrderWithoutWhatTheFileLacks()
    {
        var english = Audio("eng", 6);
        var file = File([Video(hdr: HdrFormat.Hdr10), english, Audio("fra", 2), Sub("en"), Sub("fr")]);
        Assert.Equal(
            [new("Audio", "English · 5.1"), new("Subtitles", "English, French"), new("Video", "4K HDR10 · HEVC · 38 Mb/s"), new("File", "2.85 GB")],
            MediaText.Details(file, english, episode: false));
        // An episode has no File row; the verdict ends the Video row.
        Assert.Equal(
            [new("Audio", "English · 5.1"), new("Subtitles", "English, French"), new("Video", "4K HDR10 · HEVC · 38 Mb/s · Direct play on this device")],
            MediaText.Details(file, english, episode: true, Verdict.Direct_play));
        Assert.Equal([new("Video", "SD · 38 Mb/s · Remux on this device"), new("File", "2.85 GB")],
            MediaText.Details(File([Video(null, null, null, null)]), null, episode: false, Verdict.Remux));
        // No video track: the verdict has nothing to end.
        Assert.Equal([new("Audio", "English · 5.1")], MediaText.Details(File([english], size: null), english, episode: true, Verdict.Direct_play));
        Assert.Empty(MediaText.Details(null, english, episode: false));
    }

    [Theory]
    [InlineData("en", "English")]
    [InlineData("ENG", "English")]
    [InlineData("pt-BR", "Portuguese")]
    [InlineData("zh_Hant", "Chinese")]
    [InlineData("fre", "French")]
    [InlineData("fra", "French")]
    [InlineData("ger", "German")]
    [InlineData("xx", "XX")]
    [InlineData("tlh", "TLH")]
    [InlineData("und", "Unknown")]
    [InlineData("und-x", "Unknown")]
    [InlineData("", "Unknown")]
    [InlineData(null, "Unknown")]
    public void NamesALanguage(string? code, string name) => Assert.Equal(name, MediaText.Language(code));

    [Theory]
    [InlineData("en", true)]
    [InlineData("und", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void KnowsWhetherACodeNamesALanguage(string? code, bool has) => Assert.Equal(has, MediaText.HasLanguage(code));
}
