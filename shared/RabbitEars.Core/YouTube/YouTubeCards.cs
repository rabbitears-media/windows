using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Music;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.YouTube;

/// <summary>The cards and lines the YouTube screens show, from the server's models.</summary>
public static class YouTubeCards
{
    /// <summary>A video's tile: its length, how long ago it came out and, outside its channel, the channel.</summary>
    public static Card Video(YouTubeVideo video, bool inChannel, DateOnly today) =>
        new(video.Id!.Value.ToString(), video.Title ?? "", Titles.VideoLine(video, inChannel, today), video.PosterUrl, CardShape.Landscape,
            Step(video), new VideoRoute(video.Id.Value))
        { IsTitle = true };

    public static Card Channel(YouTubeChannel channel) =>
        new(channel.Id!.Value.ToString(), channel.Title ?? "", Words.Count(channel.VideoCount ?? 0, "video"), channel.PosterUrl, CardShape.Circle,
            Step(channel), new ChannelRoute(channel.Id.Value));

    /// <summary>"212 videos", "3 unwatched" and "Last video yesterday", each left out when it is none.</summary>
    public static List<string> ChannelFacts(YouTubeChannel channel, DateOnly today) =>
        new string?[]
        {
            Words.Count(channel.VideoCount ?? 0, "video"),
            channel.UnwatchedCount is > 0 and var unwatched ? Words.Count(unwatched, "unwatched", "unwatched") : null,
            channel.LastVideoOn is { } last ? $"Last video {TimeText.Since(last, today)}" : null,
        }.OfType<string>().ToList();

    /// <summary>The facts as one line: "212 videos · 3 unwatched · Last video yesterday".</summary>
    public static string ChannelLine(YouTubeChannel channel, DateOnly today) => Words.Join([.. ChannelFacts(channel, today)]);

    /// <summary>A video's step as the server sends it, else from its watched mark and position.</summary>
    public static int Step(YouTubeVideo video) =>
        video.WatchStep ?? WatchSteps.Title(video.Watched == true, video.PositionMs ?? 0, video.DurationMs);

    /// <summary>A channel's step as the server sends it, else from its counts.</summary>
    public static int Step(YouTubeChannel channel) =>
        channel.WatchStep ?? WatchSteps.Container(channel.VideoCount ?? 0, (channel.VideoCount ?? 0) - (channel.UnwatchedCount ?? 0), started: false);

    /// <summary>
    /// A listing of videos read from the replica a page at a time, its size counted with the first
    /// page; seen gets each page's videos.
    /// </summary>
    internal static Func<int, CancellationToken, Task<ListPage<Card>>> VideoListing(
        SignedIn signedIn, VideoFilter filter, bool inChannel, Action<List<YouTubeVideo>>? seen = null)
    {
        var (replica, profile, today) = (signedIn.Sync.Replica, signedIn.ProfileId, Today(signedIn.Time));
        int? total = null;
        return async (offset, _) =>
        {
            var (rows, next, counted) = await replica.ReadAsync(db =>
            {
                var page = filter with { Offset = offset };
                var (found, following) = YouTubeRows.Videos(db, profile, page);
                return (found, following, offset == 0 ? YouTubeRows.CountVideos(db, profile, page) : (int?)null);
            });
            seen?.Invoke(rows);
            total = counted ?? total;
            return new([.. rows.Select(v => Video(v, inChannel, today))], next, total);
        };
    }

    /// <summary>The viewer's calendar day, which "how long ago" counts from.</summary>
    internal static DateOnly Today(TimeProvider time) => DateOnly.FromDateTime(time.GetLocalNow().DateTime);
}
