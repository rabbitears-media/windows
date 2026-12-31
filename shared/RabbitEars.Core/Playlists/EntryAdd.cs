using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Playlists;

/// <summary>The add Add to playlist and Add to station share, into a playlist or a station's own.</summary>
internal static class EntryAdd
{
    /// <summary>
    /// Puts the target in the playlist: null once it is in, else the editions to ask "Which edition?"
    /// from, as the server will not choose among a title's several; add the target again with the one picked.
    /// </summary>
    public static async Task<IReadOnlyList<EditionChoice>?> AddAsync(SignedIn signedIn, Guid playlistId, AddTarget target)
    {
        try
        {
            await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[playlistId].Entries.PostAsync(
                new PlaylistEntryInput { ItemId = target.ItemId, CollectionId = target.CollectionId, EditionId = target.EditionId });
            return null;
        }
        catch (Exception e) when (e is not OperationCanceledException && target is { EditionId: null, ItemId: not null } && Access.FieldsOf(e).Any(f => f.Field == "editionId"))
        {
            var read = await signedIn.Api.Items[target.ItemId.Value].GetAsync();
            List<EditionChoice> editions = [.. (read?.Editions ?? []).Where(x => x.Id is not null).Select(x => new EditionChoice(x.Id!.Value, Label(x)))];
            return editions.Count > 0 ? editions : throw new InvalidOperationException("The server named no edition to add.");
        }
    }

    /// <summary>"Extended · 3h 48m · 4K, 1080p".</summary>
    public static string Label(Edition edition)
    {
        var qualities = (edition.Copies ?? []).Select(c => c.Quality).Where(q => !string.IsNullOrEmpty(q)).Distinct();
        var minutes = edition.RuntimeMs is { } ms ? (int)Math.Min(int.MaxValue, (ms + 30_000) / 60_000) : (int?)null;
        return Words.Join(edition.Name, minutes is null ? null : TimeText.Runtime(minutes), string.Join(", ", qualities));
    }
}
