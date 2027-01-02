using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Playback;

/// <summary>One subtitle track of a file, as the rule reads it.</summary>
public sealed record SubtitleCandidate(string? Language, string? Title, bool Forced);

/// <summary>
/// The subtitle a client that picks its own tracks plays, as Account.subtitleMode states the rule:
/// for direct play of a file on the device, when the viewer has chosen no track.
/// </summary>
public static class SubtitlePick
{
    /// <summary>
    /// The index in tracks, which are in file order, of the track to show; null for none. heard is the
    /// language of the audio played, blank or und when the audio is untagged.
    /// </summary>
    public static int? Pick(SubtitleMode mode, string? subtitleLanguage, string? audioLanguage, string? heard, IReadOnlyList<SubtitleCandidate> tracks)
    {
        if (mode == SubtitleMode.Never) return null;
        var spoken = Tagged(heard) ? heard : null;
        var named = Tagged(subtitleLanguage) || Tagged(audioLanguage);
        var want = Tagged(subtitleLanguage) ? subtitleLanguage : Tagged(audioLanguage) ? audioLanguage : spoken;
        var usable = Enumerable.Range(0, tracks.Count).Where(i => !Has(tracks[i].Title, "commentary")).ToList();
        int? First(IEnumerable<int> candidates) => candidates.Cast<int?>().FirstOrDefault();
        IEnumerable<int> In(string? language) => usable.Where(i => Same(tracks[i].Language, language));
        var full = First(In(want).Where(i => !tracks[i].Forced && !Sdh(tracks[i])))
            ?? First(In(want).Where(i => !tracks[i].Forced && Sdh(tracks[i])));
        var forced = named ? First(In(want).Where(i => tracks[i].Forced))
            : First(In(spoken).Where(i => tracks[i].Forced)) ?? First(usable.Where(i => tracks[i].Forced));
        if (mode == SubtitleMode.Always) return full ?? forced;
        return spoken is not null && want is not null && !Same(spoken, want) ? full : forced;
    }

    private static bool Tagged(string? language) => !string.IsNullOrWhiteSpace(language) && !language.Trim().Equals("und", StringComparison.OrdinalIgnoreCase);

    private static bool Has(string? title, string word) => title?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;

    private static bool Sdh(SubtitleCandidate track) =>
        Has(track.Title, "sdh") || Has(track.Title, "hearing") || Has(track.Title, "deaf") || Has(track.Title, "captions")
        || System.Text.RegularExpressions.Regex.IsMatch(track.Title ?? "", @"(?<![\p{L}\p{N}_])cc(?![\p{L}\p{N}_])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Two tags are one language when the text of each before its first "-" stands for the same ISO 639-2/T code; a blank tag matches none.</summary>
    internal static bool Same(string? a, string? b) => Code(a) is { } x && Code(b) is { } y && x == y;

    private static string? Code(string? tag)
    {
        var head = (tag ?? "").Split('-')[0].Trim().ToLowerInvariant();
        if (head.Length == 0) return null;
        return Languages.Alpha3.TryGetValue(head, out var code) ? code : head;
    }
}
