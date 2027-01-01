using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Playback;

/// <summary>
/// One row of the quality menu: "Original  1080p · 38 Mb/s  Direct play". A blocked rung is shown
/// disabled, its trailing label "Wi-Fi only"; a divider follows Auto.
/// </summary>
public sealed record QualityOption(string Key, QualityChoice Choice, string Name, string Detail, string Trailing, bool Selected, bool Blocked, bool DividerAfter)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Name, Detail, Trailing]);
}

/// <summary>The quality menu and pill, as the Apple players word them.</summary>
internal static class Quality
{
    /// <summary>
    /// Away from home Auto comes first; Original and the rungs follow. At home there is no Auto,
    /// so an unpicked quality shows as Original. rung is the variant playing, which in Auto the
    /// player picks itself; until it reports one the negotiated rung stands in.
    /// </summary>
    public static List<QualityOption> Options(PlaybackStream stream, QualityChoice chosen, (int Height, long Bitrate)? rung)
    {
        var away = stream.Away == true;
        var picked = Effective(stream, chosen);
        var negotiated = stream.Negotiated;
        List<QualityOption> options = [];
        if (away)
        {
            var height = rung?.Height ?? negotiated?.Height ?? 0;
            options.Add(new QualityOption("auto", QualityChoice.Auto, "Auto", $"Now {Resolution(height)} · adjusts to your connection",
                VerdictLabel(Api.Models.Verdict.Video_transcode), picked == QualityChoice.Auto, false, true));
        }
        var rungs = stream.Rungs ?? [];
        for (var i = 0; i < rungs.Count; i++)
        {
            var r = rungs[i];
            var (width, height, bitrate) = (r.Width ?? 0, r.Height ?? 0, r.Bitrate ?? 0);
            var label = i == 0 ? MediaText.Quality(width, height) : Resolution(width, height);
            if (i == 0 && negotiated?.HdrFormat is not null) label += " HDR";
            var choice = i == 0 ? QualityChoice.Original : QualityChoice.Rung(bitrate);
            var blocked = r.Blocked == true;
            options.Add(new QualityOption(i == 0 ? "original" : $"rung-{bitrate}", choice, i == 0 ? "Original" : label,
                $"{label} · {MediaText.Bitrate(bitrate)}", blocked ? "Wi-Fi only" : VerdictLabel(r.Verdict), picked == choice, blocked, false));
        }
        return options;
    }

    /// <summary>Auto at home plays as Original.</summary>
    public static QualityChoice Effective(PlaybackStream stream, QualityChoice chosen) =>
        chosen.IsAuto && stream.Away != true ? QualityChoice.Original : chosen;

    /// <summary>"1080p · Auto · 8 Mb/s" in Auto, by the variant playing; else "4K HDR · Direct play · 38 Mb/s".</summary>
    public static string Pill(PlaybackStream stream, (int Height, long Bitrate)? rung)
    {
        var n = stream.Negotiated;
        if (n is null) return "";
        if (stream.Auto == true)
        {
            var (height, bitrate) = rung ?? (n.Height ?? 0, n.Bitrate ?? 0);
            return Words.Join(Resolution(height), "Auto", Rate(bitrate));
        }
        var quality = Resolution(n.Width ?? 0, n.Height ?? 0);
        if (n.HdrFormat is not null) quality += " HDR";
        return Words.Join(quality, VerdictLabel(n.Verdict), Rate(n.Bitrate ?? 0));
    }

    // A copied file the server has no bitrate for answers 0.
    private static string? Rate(long bitrate) => bitrate > 0 ? MediaText.Bitrate(bitrate) : null;

    /// <summary>"4K", else the nearest standard row count, so a 2.39:1 1080p file reads 1080p; "" for none.</summary>
    public static string Resolution(int width, int height)
    {
        var rows = Math.Max(height, width * 9 / 16);
        if (rows <= 0) return "";
        if (rows >= 2000) return "4K";
        int[] standard = [1440, 1080, 720, 576, 480, 360, 240];
        var match = standard.FirstOrDefault(s => rows >= s * 9 / 10);
        return $"{(match > 0 ? match : rows)}p";
    }

    public static string Resolution(int height) => Resolution(height * 16 / 9, height);

    public static string VerdictLabel(Api.Models.Verdict? verdict) => verdict switch
    {
        Api.Models.Verdict.Direct_play => "Direct play",
        Api.Models.Verdict.Remux => "Remux",
        Api.Models.Verdict.Audio_transcode => "Audio transcode",
        Api.Models.Verdict.Video_transcode => "Transcode",
        _ => "",
    };
}
