using System.Globalization;
using RabbitEars.Api.Models;

namespace RabbitEars.Core.Format;

/// <summary>One labeled line of a details block, such as Audio "English · 5.1".</summary>
public sealed record DetailRow(string Label, string Value);

/// <summary>One part of a header's format line: a glyph of the icon font and its words.</summary>
public sealed record FormatPart(string Glyph, string Text);

/// <summary>What the details screens and the player say about a media file and its tracks.</summary>
public static class MediaText
{
    private static readonly Dictionary<int, string> ChannelNames = new() { [1] = "Mono", [2] = "Stereo", [6] = "5.1", [8] = "7.1" };

    /// <summary>"4K", "1080p", "720p" or "SD" by the server's bands (width or height), so 1920x804 reads 1080p; "SD" when neither is known.</summary>
    public static string Quality(int? width, int? height) => (width ?? 0, height ?? 0) switch
    {
        ( >= 3200, _) or (_, >= 2000) => "4K",
        ( >= 1600, _) or (_, >= 1000) => "1080p",
        ( >= 1200, _) or (_, >= 700) => "720p",
        _ => "SD",
    };

    /// <summary>"640 kb/s", "8 Mb/s", "8.5 Mb/s", "38 Mb/s".</summary>
    public static string Bitrate(long bitsPerSecond)
    {
        if (bitsPerSecond < 1_000_000) return $"{(bitsPerSecond / 1000).ToString(CultureInfo.InvariantCulture)} kb/s";
        var mbps = bitsPerSecond / 1_000_000.0;
        return mbps >= 10 || mbps == Math.Round(mbps)
            ? $"{Math.Round(mbps, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)} Mb/s"
            : $"{mbps.ToString("0.0", CultureInfo.InvariantCulture)} Mb/s";
    }

    /// <summary>A size in decimal units: "512 KB", "38.4 MB", "2.85 GB", "12 bytes"; trailing zeros dropped.</summary>
    public static string FileSize(long bytes)
    {
        if (bytes < 1000) return bytes == 1 ? "1 byte" : $"{Math.Max(0, bytes).ToString(CultureInfo.InvariantCulture)} bytes";
        string[] units = ["KB", "MB", "GB", "TB"];
        int[] digits = [0, 1, 2, 2];
        var value = bytes / 1000.0;
        var unit = 0;
        while (unit < units.Length - 1 && Math.Round(value, digits[unit]) >= 1000) { value /= 1000; unit++; }
        var format = digits[unit] == 0 ? "0" : "0." + new string('#', digits[unit]);
        return $"{value.ToString(format, CultureInfo.InvariantCulture)} {units[unit]}";
    }

    /// <summary>The file's name and size: "Dune.mkv · 38.4 GB", the size alone without a path.</summary>
    public static string FileLine(string? path, long? sizeBytes)
    {
        var name = path?[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        return Words.Join(name, sizeBytes is { } size ? FileSize(size) : null);
    }

    /// <summary>"4K HDR10 · HEVC · 38 Mb/s": quality, HDR format if any, codec, and the file's bitrate if known; "" for no video track.</summary>
    public static string VideoLine(Track? video, long? fileBitrate)
    {
        if (video is null) return "";
        var quality = Quality(video.Width, video.Height);
        if (video.HdrFormat is { } hdr) quality += " " + HdrName(hdr);
        return Words.Join(quality, video.Codec?.ToUpperInvariant(), fileBitrate is { } bitrate ? Bitrate(bitrate) : null);
    }

    private static string HdrName(HdrFormat hdr) => hdr switch
    {
        HdrFormat.Hdr10 => "HDR10",
        HdrFormat.Hdr10plus => "HDR10+",
        HdrFormat.Dolby_vision => "Dolby Vision",
        HdrFormat.Hlg => "HLG",
        _ => "HDR",
    };

    /// <summary>
    /// What a file plays as, for the header: resolution, HDR, the default audio (ending "Atmos" where it is), the subtitle
    /// languages, each with its glyph; a part the file lacks is left out.
    /// </summary>
    public static IReadOnlyList<FormatPart> FormatParts(MediaFile? file)
    {
        var tracks = file?.Tracks ?? [];
        var video = tracks.FirstOrDefault(t => t.Kind == TrackKind.Video);
        var audio = DefaultAudio(tracks);
        var atmos = audio?.Profile?.Contains("atmos", StringComparison.OrdinalIgnoreCase) == true ? "Atmos" : null;
        var parts = new List<FormatPart>();
        void Add(string glyph, string? text)
        {
            if (!string.IsNullOrEmpty(text)) parts.Add(new(glyph, text));
        }
        Add("\uE7F4", video is { Height: > 0 } ? Quality(video.Width, video.Height) : null);
        Add("\uE706", video?.HdrFormat is { } hdr ? HdrName(hdr) : null);
        Add("\uE767", audio is null ? null : Words.Join(TrackLabel(audio), atmos));
        Add("\uE7F0", Words.List(tracks.Where(t => t.Kind == TrackKind.Subtitle).Select(t => Language(t.Language)).Distinct()));
        return parts;
    }

    /// <summary>
    /// What a file plays as, as one line: "1080p · HDR10 · English · 5.1 · Atmos · English, French" (the parts of
    /// <see cref="FormatParts"/>).
    /// </summary>
    public static string FormatLine(MediaFile? file) => Words.Join([.. FormatParts(file).Select(p => p.Text)]);

    /// <summary>"Direct play on this device", or how the server converts; "" for no verdict.</summary>
    public static string Playability(Verdict? verdict) =>
        Playback.Quality.VerdictLabel(verdict) is { Length: > 0 } label ? $"{label} on this device" : "";

    /// <summary>
    /// The details block under an overview, in order: Audio (the track Play starts), Subtitles, Video, File (the size; none
    /// for an episode). A line the file lacks is left out. <paramref name="verdict"/> ends the Video line, "· Direct play on this device".
    /// </summary>
    public static IReadOnlyList<DetailRow> Details(MediaFile? file, Track? audio, bool episode, Verdict? verdict = null)
    {
        if (file is null) return [];
        var tracks = file.Tracks ?? [];
        List<DetailRow> rows = [];
        void Add(string label, string value)
        {
            if (value.Length > 0) rows.Add(new(label, value));
        }
        Add("Audio", audio is null ? "" : TrackLabel(audio));
        Add("Subtitles", SubtitleLine(tracks));
        var video = VideoLine(tracks.FirstOrDefault(t => t.Kind == TrackKind.Video), file.Bitrate);
        Add("Video", video.Length > 0 ? Words.Join(video, Playability(verdict)) : "");
        if (!episode) Add("File", FileLine(null, file.SizeBytes));
        return rows;
    }

    /// <summary>
    /// "English · 5.1" for audio ("5.1" with no language, else the codec when the channels are
    /// unknown); "English", "English SDH" or "English (forced)" for subtitles.
    /// </summary>
    public static string TrackLabel(Track track)
    {
        var language = Language(track.Language);
        if (track.Kind == TrackKind.Audio)
        {
            var channels = track.Channels is { } n ? ChannelNames.GetValueOrDefault(n, $"{n} ch") : track.Codec?.ToUpperInvariant() ?? "";
            return HasLanguage(track.Language) ? Words.Join(language, channels) : channels;
        }
        var label = track.Title is { Length: > 0 } title
            ? title.Contains(language, StringComparison.OrdinalIgnoreCase) ? title : $"{language} {title}"
            : language;
        return track.Forced == true ? $"{label} (forced)" : label;
    }

    /// <summary>
    /// The Subtitles line: every distinct label for three tracks or fewer; past that, the English
    /// labels and a count of the other languages ("English, English SDH, +2 other languages"), or
    /// the count alone ("5 languages") with no English unless the others are one language. "" for none.
    /// </summary>
    public static string SubtitleLine(IEnumerable<Track> tracks)
    {
        var subtitles = tracks.Where(t => t.Kind == TrackKind.Subtitle).ToList();
        var english = subtitles.Where(t => IsEnglish(t.Language)).ToList();
        var others = subtitles.Where(t => !IsEnglish(t.Language)).Select(t => Language(t.Language)).Distinct().Count();
        if (subtitles.Count <= 3 || (english.Count == 0 && others == 1)) return Labels(subtitles);
        if (english.Count == 0) return Words.Count(others, "language");
        return others == 0 ? Labels(english) : $"{Labels(english)}, +{Words.Count(others, "other language")}";
    }

    /// <summary>The default audio track, else the first; null for none.</summary>
    public static Track? DefaultAudio(IEnumerable<Track> tracks)
    {
        var audio = tracks.Where(t => t.Kind == TrackKind.Audio).ToList();
        return audio.FirstOrDefault(t => t.IsDefault == true) ?? audio.FirstOrDefault();
    }

    /// <summary>The English name of a language code (ISO 639-1 or 639-2, any region dropped): the code in capitals for one not known here, "Unknown" for none or und.</summary>
    public static string Language(string? code)
    {
        var language = BaseLanguage(code);
        if (language.Length == 0 || language == "und") return "Unknown";
        return Languages.Names.TryGetValue(language, out var name) ? name : language.ToUpperInvariant();
    }

    /// <summary>Whether a code names a language (not missing and not und).</summary>
    public static bool HasLanguage(string? code) => BaseLanguage(code) is { Length: > 0 } language && language != "und";

    private static string BaseLanguage(string? code) =>
        (code ?? "").Split('-', '_')[0].Trim().ToLowerInvariant();

    private static bool IsEnglish(string? code) => BaseLanguage(code) is "en" or "eng";

    private static string Labels(IEnumerable<Track> tracks) => string.Join(", ", tracks.Select(TrackLabel).Distinct());
}
