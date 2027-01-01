using RabbitEars.Api.Models;

namespace RabbitEars.Core.Playback;

/// <summary>
/// Skip Intro and Skip Credits in one playback, as MediaSegment's description has every player do
/// it, by the profile's introSkip and creditsSkip as they stand at each check. Auto skips each
/// segment at most once, when play starts in it or reaches it; one the viewer seeks into is theirs
/// and shows its Skip control.
/// </summary>
internal sealed class SegmentSkips(IReadOnlyList<MediaSegment> segments)
{
    /// <summary>Credits ending this near the file's end end playback when skipped, so Up next follows.</summary>
    public const long CreditsEndMs = 5000;

    private readonly HashSet<Guid> done = [];

    public static string? Label(MediaSegment segment) => segment.Kind switch
    {
        MediaSegment_kind.Intro => "Skip Intro",
        MediaSegment_kind.Credits => "Skip Credits",
        _ => null,
    };

    /// <summary>Where skipping it seeks: its end, or the file's end for credits that end within CreditsEndMs of it.</summary>
    public static long Target(MediaSegment segment, long? durationMs)
    {
        var end = segment.EndMs ?? 0;
        return segment.Kind == MediaSegment_kind.Credits && durationMs is { } d && d - end <= CreditsEndMs ? d : end;
    }

    /// <summary>The viewer moved the playhead to ms.</summary>
    public void Seeked(long ms)
    {
        if (At(ms, null) is { Id: { } id }) done.Add(id);
    }

    /// <summary>At ms as it plays: the segment whose Skip control shows, or the one to skip now.</summary>
    public (MediaSegment? Show, MediaSegment? Skip) Check(long ms, long? durationMs, SkipMode? intro, SkipMode? credits)
    {
        if (At(ms, durationMs) is not { } segment || Label(segment) is null) return (null, null);
        var mode = (segment.Kind == MediaSegment_kind.Intro ? intro : credits) ?? SkipMode.Button;
        if (mode == SkipMode.Off) return (null, null);
        if (mode == SkipMode.Auto && segment.Id is { } id && done.Add(id)) return (null, segment);
        return (segment, null);
    }

    /// <summary>At or past its start and before its end, or the file's when that comes first.</summary>
    private MediaSegment? At(long ms, long? durationMs) =>
        segments.FirstOrDefault(s => ms >= (s.StartMs ?? 0) && ms < Math.Min(s.EndMs ?? 0, durationMs ?? long.MaxValue));
}
