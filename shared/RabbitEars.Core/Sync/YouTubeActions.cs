using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

/// <summary>A channel's watch mark, applied to the replica and queued for replay.</summary>
public static class YouTubeActions
{
    /// <summary>
    /// putYouTubeChannelWatchState: every video of the channel marked at once, as the server marks
    /// each (no position) unless its state changed after this. A channel of more videos than an
    /// action may touch is marked on the server at once.
    /// </summary>
    public static async Task PutChannelWatchStateAsync(this ActionQueue queue, bool watched, Guid channel, Guid profileId)
    {
        var videos = await queue.Replica.ReadAsync(db => YouTubeRows.VideoIds(db, channel)).ConfigureAwait(false);
        await queue.ActAsync(profileId, "putYouTubeChannelWatchState",
            at => queue.Api.Profiles[profileId].Youtube.Channels[channel].WatchState.ToPutRequestInformation(
                new YouTubeChannelWatchInput { Watched = watched, At = at }),
            [.. videos.Select(v => ActionQueue.Touch("watch_state", profileId, v))],
            (db, at) => WatchActions.Mark(db, profileId, videos, watched, at)).ConfigureAwait(false);
    }
}
