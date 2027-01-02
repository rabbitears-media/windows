namespace RabbitEars.Core.Sync;

/// <summary>What a screen reads again when its tables change.</summary>
public enum ReplicaGroup
{
    Library,
    Watched,
    Progress,
    Playlists,
    Stations,
    Household,
    Favorites,
}

/// <summary>
/// A row's primary key, its parts in key order: an id as a <see cref="Guid"/>, an integer as a
/// long, text as a string. A key a diff writes and one an action touches compare equal.
/// </summary>
public sealed class RowKey(params object[] parts) : IEquatable<RowKey>
{
    public IReadOnlyList<object> Parts { get; } = parts;

    public bool Equals(RowKey? other) => other is not null && Parts.SequenceEqual(other.Parts);

    public override bool Equals(object? obj) => Equals(obj as RowKey);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var part in Parts) hash.Add(part);
        return hash.ToHashCode();
    }

    public override string ToString() => string.Join(" ", Parts);
}

/// <summary>What one commit changed in one group: every row of it, or these rows by table, deleted ones among them.</summary>
public sealed record ReplicaChange(ReplicaGroup Group, IReadOnlyDictionary<string, IReadOnlySet<RowKey>>? Rows)
{
    /// <summary>The tables it names rows of; null for everything.</summary>
    public IEnumerable<string>? Tables => Rows?.Keys;

    /// <summary>
    /// The ids after the profile in the keys it names: the items of watch states, the playlists and
    /// collections of progress; null for everything.
    /// </summary>
    public IReadOnlySet<Guid>? Ids => Rows?.Values.SelectMany(keys => keys).Select(k => k.Parts.Count > 1 ? k.Parts[1] : null).OfType<Guid>().ToHashSet();

    /// <summary>Whether it names the row, or everything.</summary>
    public bool Names(string table, RowKey key) => Rows is null || Rows.TryGetValue(table, out var keys) && keys.Contains(key);

    /// <summary>
    /// The change as profile hears it: a key of another profile's in a table of
    /// <see cref="ReplicaChanges.ProfileRows"/> left out, and null when none is left. With no
    /// profile, no such key is heard.
    /// </summary>
    internal ReplicaChange? HeardBy(Guid? profile)
    {
        if (Rows is null) return this;
        var kept = new Dictionary<string, IReadOnlySet<RowKey>>();
        foreach (var (table, keys) in Rows)
        {
            var heard = ReplicaChanges.ProfileRows.Contains(table) ? keys.Where(k => profile is { } p && p.Equals(k.Parts[0])).ToHashSet() : keys;
            if (heard.Count > 0) kept[table] = heard;
        }
        return kept.Count == 0 ? null : this with { Rows = kept };
    }
}

/// <summary>
/// What a write changed, which every writer answers with; the replica's followers hear it once the
/// write commits, and nothing of it on rollback.
/// </summary>
public sealed class ReplicaChanges
{
    /// <summary>The replica's tables by the group a change to them names; a table in none moves no group.</summary>
    internal static readonly IReadOnlyDictionary<ReplicaGroup, string[]> Groups = new Dictionary<ReplicaGroup, string[]>
    {
        [ReplicaGroup.Library] =
        [
            "library", "item", "item_metadata", "item_genre", "genre", "person", "credit", "item_keyword", "edition",
            "edition_file", "media_file", "track", "chapter", "occasion", "occasion_keyword", "occasion_item",
            "occasion_exclusion", "occasion_phrase", "server_info", "collection", "collection_movie", "account_allow",
            "holiday", "holiday_date", "holiday_color", "smart_list", "shown_metadata", "shown_genre", "shown_keyword",
        ],
        [ReplicaGroup.Watched] = ["watch_state"],
        [ReplicaGroup.Progress] = ["playlist_progress", "collection_progress", "show_progress"],
        [ReplicaGroup.Playlists] = ["playlist", "playlist_entry", "playlist_share", "playlist_household_share", "cover", "smart_list"],
        [ReplicaGroup.Stations] = ["station", "station_day", "station_time", "station_program", "station_loop", "cover"],
        [ReplicaGroup.Household] =
        [
            "household", "account", "account_card", "friend_card", "household_member", "adult_link", "profile_offer",
            "friendship", "friend_request", "friend_request_in", "friend_request_decline", "profile_offer_in",
            "profile_offer_decline", "home_row",
        ],
        [ReplicaGroup.Favorites] = ["favorite", "favorite_playlist", "favorite_collection"],
    };

    /// <summary>Tables whose rows are each one profile's, its id first in their key.</summary>
    internal static readonly IReadOnlySet<string> ProfileRows = new HashSet<string>
    {
        "watch_state", "playlist_progress", "collection_progress", "show_progress", "favorite", "favorite_playlist",
        "favorite_collection", "account_allow", "home_row",
    };

    private readonly Dictionary<string, HashSet<RowKey>> rows = [];
    private readonly HashSet<ReplicaGroup> whole = [];

    /// <summary>A write to no table a group names, as one to the queue alone.</summary>
    public static ReplicaChanges None => new();

    /// <summary>Every group whole, as on a new replica or another profile shown.</summary>
    internal static ReplicaChanges Everything
    {
        get
        {
            var changes = new ReplicaChanges();
            changes.whole.UnionWith(Enum.GetValues<ReplicaGroup>());
            return changes;
        }
    }

    public void Add(string table, RowKey key)
    {
        if (!rows.TryGetValue(table, out var keys)) rows[table] = keys = [];
        keys.Add(key);
    }

    /// <summary>The first key part of each row changed, by table.</summary>
    internal IReadOnlyDictionary<string, List<object>> FirstParts => rows.ToDictionary(r => r.Key, r => r.Value.Select(k => k.Parts[0]).ToList());

    /// <summary>A change for each group it names, in group order; none for a write that changed nothing.</summary>
    internal List<ReplicaChange> PerGroup()
    {
        var changes = new List<ReplicaChange>();
        foreach (var group in Enum.GetValues<ReplicaGroup>())
        {
            if (whole.Contains(group))
            {
                changes.Add(new ReplicaChange(group, null));
                continue;
            }
            var named = rows.Where(r => Groups[group].Contains(r.Key) && r.Value.Count > 0)
                .ToDictionary(r => r.Key, r => (IReadOnlySet<RowKey>)r.Value);
            if (named.Count > 0) changes.Add(new ReplicaChange(group, named));
        }
        return changes;
    }
}
