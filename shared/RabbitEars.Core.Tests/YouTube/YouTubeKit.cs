using System.Globalization;
using RabbitEars.Core.Tests.Music;

namespace RabbitEars.Core.Tests.YouTube;

/// <summary>A clock that stands at one instant, in UTC.</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>YouTube models hand-written to the spec, as no recorded fixtures exist; the day is Dec 31, 2026.</summary>
internal static class YouTubeJson
{
    public static readonly FixedClock Clock = new(DateTimeOffset.Parse("2026-12-31T15:00:00Z", CultureInfo.InvariantCulture));

    public static MusicRig Rig(params string[] features) => new(Clock, features);

    public static string Channel(int n, string title, int videos = 212, int unwatched = 3, string? lastVideoOn = "2026-12-30", int? step = null) =>
        $$"""{"id":"{{MusicRig.Id(n)}}","libraryId":"{{MusicRig.Id(910)}}","externalId":"UC{{n}}","title":"{{title}}","videoCount":{{videos}},"unwatchedCount":{{unwatched}},"lastVideoOn":{{Text(lastVideoOn)}},"watchStep":{{Number(step)}},"forKids":false,"audience":"everyone","shownAudience":"everyone","posterUrl":"/api/v2/artwork/poster/{{n}}","addedAt":"2026-01-01T00:00:00Z"}""";

    public static string Video(int n, string title, int channel = 600, string channelTitle = "Veritasium", bool watched = false, long positionMs = 0, int? step = null, bool unavailable = false, int? height = 1080) =>
        $$"""{"id":"{{MusicRig.Id(n)}}","libraryId":"{{MusicRig.Id(910)}}","channelId":"{{MusicRig.Id(channel)}}","channelTitle":"{{channelTitle}}","title":"{{title}}","durationMs":725000,"publishedOn":"2026-12-28","watched":{{(watched ? "true" : "false")}},"positionMs":{{positionMs}},"watchStep":{{Number(step)}},"unavailable":{{(unavailable ? "true" : "false")}},"height":{{Number(height)}},"posterUrl":"/api/v2/artwork/poster/{{n}}","addedAt":"2026-01-01T00:00:00Z"}""";

    /// <summary>A page without a total, as YouTube listings answer.</summary>
    public static string Page(string[] items, int? next = null) =>
        $$"""{"items":[{{string.Join(",", items)}}],"nextOffset":{{Number(next)}}}""";

    public static string Page(params string[] items) => Page(items, null);

    private static string Number(int? n) => n?.ToString(CultureInfo.InvariantCulture) ?? "null";

    private static string Text(string? s) => s is null ? "null" : $"\"{s}\"";
}
