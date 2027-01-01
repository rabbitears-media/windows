namespace RabbitEars.Core.Sync;

/// <summary>
/// Which watch changes pass while an item plays on this device. Its position reports come back
/// every report interval as changes naming its watch state alone, which every screen would read
/// again for. One heard under <see cref="SettledMs"/> into the item passes, as does the first heard
/// from there on; the rest wait, and come back as one change once the item no longer plays here.
/// Every other change passes.
/// </summary>
internal sealed class PlaybackEcho
{
    /// <summary>
    /// A report interval past where a position is first kept (watchstate.MinResumeMs): by then a
    /// report keeping one has been made, so the first change heard from here on carries it.
    /// </summary>
    internal const long SettledMs = 5000 + 10_000;

    private readonly object gate = new();
    private readonly Dictionary<string, HashSet<RowKey>> held = [];
    private Guid? item;
    private long positionMs;
    private bool settled;

    /// <summary>item plays here at positionMs from now, or nothing does: what was held for another comes back as one change.</summary>
    public ReplicaChange? Play(Guid? item, long positionMs)
    {
        lock (gate)
        {
            this.positionMs = positionMs;
            if (item == this.item) return null;
            this.item = item;
            settled = false;
            if (held.Count == 0) return null;
            var change = new ReplicaChange(ReplicaGroup.Watched, held.ToDictionary(h => h.Key, h => (IReadOnlySet<RowKey>)h.Value.ToHashSet()));
            held.Clear();
            return change;
        }
    }

    /// <summary>Whether change, as the viewer hears it, passes now; one that does not waits for <see cref="Play"/>.</summary>
    public bool Passes(ReplicaChange change)
    {
        lock (gate)
        {
            if (item is not { } playing || change is not { Group: ReplicaGroup.Watched, Rows: { Count: 1 } rows } || !rows.ContainsKey("watch_state")
                || change.Ids is not { Count: 1 } ids || !ids.Contains(playing) || positionMs < SettledMs) return true;
            if (!settled)
            {
                settled = true;
                return true;
            }
            if (!held.TryGetValue("watch_state", out var keys)) held["watch_state"] = keys = [];
            keys.UnionWith(rows["watch_state"]);
            return false;
        }
    }
}
