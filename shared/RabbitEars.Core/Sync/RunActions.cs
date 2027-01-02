using RabbitEars.Api.Models;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Sync;

/// <summary>
/// Writes of a show's run, each applied to the replica as the server applies it and queued. Every
/// one needs a server whose Health.features lists show-runs; for an older one, or one not known, it
/// queues nothing.
/// </summary>
public static class RunActions
{
    /// <summary>putShowRun: the run goes to the episode the show's or season's button plays, which the caller has worked out from the replica.</summary>
    public static async Task PutShowRunAsync(this ActionQueue queue, Guid profileId, Guid show, Guid episode, bool restart = false)
    {
        if (!queue.Lists(ServerFeatures.ShowRuns)) return;
        await queue.ActAsync(profileId, "putShowRun",
            at => queue.Api.Profiles[profileId].Shows[show].Run.ToPutRequestInformation(new ShowRunInput { EpisodeId = episode, Restart = restart ? true : null, At = at }),
            [ActionQueue.Touch("show_progress", profileId, show)],
            (db, at) => Runs.Start(db, profileId, show, episode, at.ToUnixTimeMilliseconds(), restart)).ConfigureAwait(false);
    }

    /// <summary>
    /// deleteShowRun with clearPosition: Dismiss on a show or season, which ends the run and clears
    /// the resume position of the episode it is at; watch marks and counts stay.
    /// </summary>
    public static async Task DeleteShowRunAsync(this ActionQueue queue, Guid profileId, Guid show)
    {
        if (!queue.Lists(ServerFeatures.ShowRuns)) return;
        var current = await queue.Replica.ReadAsync(db => Runs.CurrentItem(db, profileId, "show_progress", show)).ConfigureAwait(false);
        await queue.ActAsync(profileId, "deleteShowRun",
            at => queue.Api.Profiles[profileId].Shows[show].Run.ToDeleteRequestInformation(q =>
            {
                q.QueryParameters.At = at;
                q.QueryParameters.ClearPosition = true;
            }),
            [ActionQueue.Touch("show_progress", profileId, show), .. current is { } item ? [ActionQueue.Touch("watch_state", profileId, item)] : Array.Empty<SyncTouched>()],
            (db, at) =>
            {
                var ms = at.ToUnixTimeMilliseconds();
                if (current is { } item) Runs.ClearPositions(db, profileId, [item], ms);
                Runs.End(db, profileId, [("show_progress", show)], ms);
            }).ConfigureAwait(false);
    }
}
