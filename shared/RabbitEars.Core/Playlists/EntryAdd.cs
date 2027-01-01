using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Playlists;

/// <summary>The add Add to playlist and Add to station share, into a playlist or a station's own.</summary>
internal static class EntryAdd
{
    /// <summary>The kinds of item whose entry plays one edition.</summary>
    private static readonly HashSet<string> Titles = ["movie", "episode", "song", "video"];

    private static readonly Dictionary<PlaylistKind, string[]> Holds = new()
    {
        [PlaylistKind.Movies] = ["movie"],
        [PlaylistKind.Tv] = ["show", "season", "episode"],
        [PlaylistKind.Music] = ["artist", "album", "song"],
        [PlaylistKind.Youtube] = ["video", "channel"],
    };

    /// <summary>
    /// Puts the target in the playlist after its last entry, queued under client ids: null once it
    /// is in, else the editions to ask "Which edition?" from, as a title of several editions added
    /// without one is not chosen for; add the target again with the one picked.
    /// </summary>
    public static async Task<IReadOnlyList<EditionChoice>?> AddAsync(SignedIn signedIn, Guid playlistId, AddTarget target)
    {
        var profile = signedIn.ProfileId;
        var prepared = await signedIn.Sync.Replica.ReadAsync(db => Prepare(db, profile, playlistId, target));
        if (prepared.Ask is { } ask) return ask;
        var queue = signedIn.Sync.Queue;
        if (target.PlaylistId is not null || target.ItemIds is not null) await queue.AddPlaylistEntriesAsync(profile, playlistId, prepared.Entries);
        else await queue.AddPlaylistEntryAsync(profile, playlistId, prepared.Entries[0]);
        return null;
    }

    private static (List<PlaylistEntryInput> Entries, List<EditionChoice>? Ask) Prepare(SqliteConnection db, Guid profile, Guid playlistId, AddTarget target)
    {
        var playlist = PlaylistRows.One(db, profile, playlistId) ?? throw new PlaylistRefusalException("That playlist isn’t available.");
        if (playlist.Access is not (PlaylistAccess.Owner or PlaylistAccess.Write) || playlist.Smart == true)
            throw new PlaylistRefusalException("Your access to this playlist does not allow that.");
        if (target.PlaylistId is not null || target.ItemIds is not null)
        {
            var ids = target.ItemIds is { } picked ? picked.ToList() : PlaylistRows.Entries(db, profile, target.PlaylistId!.Value).Select(e => e.ItemId).OfType<Guid>().ToList();
            var ranks = PlaylistRows.RanksLast(db, playlistId, ids.Count);
            return ([.. ids.Zip(ranks, (id, rank) => Input(id, null, Kind(db, id, playlist) is var kind && Titles.Contains(kind) ? CatalogRows.Editions(db, id).FirstOrDefault()?.Id : null, rank))], null);
        }
        var rank1 = PlaylistRows.RankAt(db, playlistId, null, int.MaxValue);
        if (target.CollectionId is { } collection)
            return playlist.Kind == PlaylistKind.Movies ? ([Input(null, collection, null, rank1)], null) : throw PlaylistRefusalException.WrongKind;
        var item = target.ItemId ?? throw new InvalidOperationException("The target names nothing to add.");
        var edition = target.EditionId;
        if (edition is null && Titles.Contains(Kind(db, item, playlist)))
        {
            // The server takes a title's only edition, and refuses one of several unnamed.
            var editions = CatalogRows.Editions(db, item);
            if (editions.Count > 1) return ([], [.. editions.Select(e => new EditionChoice(e.Id!.Value, Label(e)))]);
            edition = editions.FirstOrDefault()?.Id;
        }
        return ([Input(item, null, edition, rank1)], null);
    }

    private static PlaylistEntryInput Input(Guid? item, Guid? collection, Guid? edition, string rank) =>
        new() { Id = Guid.CreateVersion7(), ItemId = item, CollectionId = collection, EditionId = edition, Rank = rank };

    /// <summary>The kind of an item the playlist holds, as service.Holds decides.</summary>
    private static string Kind(SqliteConnection db, Guid item, Playlist playlist) =>
        db.Text("SELECT kind FROM item WHERE id = ?1", item) is { } kind
            ? playlist.Kind is { } k && Holds.TryGetValue(k, out var holds) && holds.Contains(kind) ? kind : throw PlaylistRefusalException.WrongKind
            : throw new PlaylistRefusalException("That item isn’t available.");

    /// <summary>"Extended · 3h 48m · 4K, 1080p".</summary>
    public static string Label(Edition edition)
    {
        var qualities = (edition.Copies ?? []).Select(c => c.Quality).Where(q => !string.IsNullOrEmpty(q)).Distinct();
        var minutes = edition.RuntimeMs is { } ms ? (int)Math.Min(int.MaxValue, (ms + 30_000) / 60_000) : (int?)null;
        return Words.Join(edition.Name, minutes is null ? null : TimeText.Runtime(minutes), string.Join(", ", qualities));
    }
}
