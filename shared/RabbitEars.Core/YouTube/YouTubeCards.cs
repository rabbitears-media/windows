using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.YouTube;

/// <summary>The cards and lines the YouTube screens show, from the server's models.</summary>
public static class YouTubeCards
{
    /// <summary>A video's tile: its length, how long ago it came out and, outside its channel, the channel.</summary>
    public static Card Video(YouTubeVideo video, bool inChannel, DateOnly today) =>
        // shortcut: a video tile plays at once, as no route opens a video's page; route it to VideoRoute once Routes has one.
        new(video.Id!.Value.ToString(), video.Title ?? "", Titles.VideoLine(video, inChannel, today), video.PosterUrl, CardShape.Landscape,
            Step(video), new PlayerRoute(new PlayRequest(video.Id.Value)));

    public static Card Channel(YouTubeChannel channel) =>
        new(channel.Id!.Value.ToString(), channel.Title ?? "", Words.Count(channel.VideoCount ?? 0, "video"), channel.PosterUrl, CardShape.Circle,
            Step(channel), new ChannelRoute(channel.Id.Value));

    /// <summary>"212 videos · 3 unwatched · Last video yesterday", each part left out when it is none.</summary>
    public static string ChannelLine(YouTubeChannel channel, DateOnly today) => Words.Join(
        Words.Count(channel.VideoCount ?? 0, "video"),
        channel.UnwatchedCount is > 0 and var unwatched ? Words.Count(unwatched, "unwatched", "unwatched") : null,
        channel.LastVideoOn is { } last ? $"Last video {TimeText.Since(last, today)}" : null);

    /// <summary>A video's step as the server sends it, else from its watched mark and position.</summary>
    public static int Step(YouTubeVideo video) =>
        video.WatchStep ?? WatchSteps.Title(video.Watched == true, video.PositionMs ?? 0, video.DurationMs);

    /// <summary>A channel's step as the server sends it, else from its counts.</summary>
    public static int Step(YouTubeChannel channel) =>
        channel.WatchStep ?? WatchSteps.Container(channel.VideoCount ?? 0, (channel.VideoCount ?? 0) - (channel.UnwatchedCount ?? 0), started: false);

    /// <summary>The viewer's calendar day, which "how long ago" counts from.</summary>
    internal static DateOnly Today(TimeProvider time) => DateOnly.FromDateTime(time.GetLocalNow().DateTime);
}
