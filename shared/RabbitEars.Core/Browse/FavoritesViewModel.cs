using System.Collections.ObjectModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>
/// The profile's favorites, a section for each kind that has any, most recently favorited first within it.
/// Songs and videos are not listed: nothing here opens one. The stars, titles and collections are read
/// from the replica; it reads again on a star, library or playlist change, and on a watch change naming
/// a starred title or a movie of a starred collection.
/// </summary>
public sealed class FavoritesViewModel : ScreenViewModel
{
    private static readonly (FavoriteKind Kind, string Key, string Title)[] Order =
    [
        (FavoriteKind.Movie, "movies", "Movies"), (FavoriteKind.Show, "shows", "TV"), (FavoriteKind.Season, "seasons", "Seasons"),
        (FavoriteKind.Episode, "episodes", "Episodes"), (FavoriteKind.Collection, "collections", "Collections"),
        (FavoriteKind.Playlist, "playlists", "Playlists"), (FavoriteKind.Album, "albums", "Albums"),
        (FavoriteKind.Artist, "artists", "Artists"), (FavoriteKind.Channel, "channels", "Channels"),
    ];

    private readonly SignedIn signedIn;

    /// <summary>The starred titles and the movies of starred collections, whose watching the cards show.</summary>
    private HashSet<Guid> watched = [];

    public FavoritesViewModel(SignedIn signedIn, FavoritesRoute route)
    {
        this.signedIn = signedIn;
        var replica = signedIn.Sync.Replica;
        FollowReplica(replica, ReplicaGroup.Favorites);
        FollowReplica(replica, ReplicaGroup.Library);
        FollowReplica(replica, ReplicaGroup.Playlists);
        Follow(replica.OnChange(c =>
        {
            if (c.Group == ReplicaGroup.Watched) _ = WatchedAsync(c.Ids);
        }));
    }

    public string Title => "Favorites";

    public string EmptyText => "Nothing favorited yet.";

    public ObservableCollection<CardSection> Sections { get; } = [];

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        var (starred, titles, marks, collections, movies) = await signedIn.Sync.Replica.ReadAsync(db =>
        {
            var stars = CatalogRows.Starred(db, profile);
            var items = ReplicaRows.ItemsByIds(db, profile,
                stars.Where(s => s.Kind is FavoriteKind.Movie or FavoriteKind.Show or FavoriteKind.Season or FavoriteKind.Episode).Select(s => s.Id));
            var kept = stars.Where(s => s.Kind == FavoriteKind.Collection).Select(s => s.Id).ToHashSet();
            return (stars, items.ToDictionary(i => i.Id!.Value), ReplicaMarks.Read(db, profile, items),
                CatalogRows.Collections(db, profile).Where(c => kept.Contains(c.Id!.Value)).ToDictionary(c => c.Id!.Value),
                db.Rows($"SELECT item_id FROM collection_movie WHERE {ReplicaRows.InIds("collection_id", "?1")}", r => ReplicaRows.Id(r, "item_id")!.Value, ReplicaRows.Json(kept)));
        });
        watched = [.. titles.Keys, .. movies];

        var sections = new List<CardSection>();
        foreach (var (kind, key, title) in Order)
        {
            var ids = starred.Where(s => s.Kind == kind).Select(s => s.Id).ToList();
            var cards = new List<Card?>();
            if (kind is FavoriteKind.Movie or FavoriteKind.Show or FavoriteKind.Season or FavoriteKind.Episode)
                cards.AddRange(ids.Select(id => titles.TryGetValue(id, out var item) ? Cards.Item(item, marks) : null));
            else if (kind == FavoriteKind.Collection)
                cards.AddRange(ids.Select(id => collections.TryGetValue(id, out var collection) ? Cards.Collection(collection) : null));
            else
                foreach (var chunk in ids.Chunk(8))
                    cards.AddRange(await Task.WhenAll(chunk.Select(id => CardAsync(kind, id, cancel))));
            var list = cards.OfType<Card>().ToList();
            if (list.Count > 0) sections.Add(new CardSection(key, title, list));
        }
        cancel.ThrowIfCancellationRequested();
        Sections.Patch(sections, s => s.Key);
    }

    private async Task WatchedAsync(IReadOnlySet<Guid>? ids)
    {
        if (ids is null || (await signedIn.Sync.Replica.ReadAsync(db => ReplicaMarks.Moved(db, ids))).Overlaps(watched)) Changed();
    }

    /// <summary>
    /// shortcut: playlist, album, artist and channel cards still come from the server, one call each, and
    /// are left out when it cannot answer; read them from the replica once its playlist and music rows land.
    /// </summary>
    private async Task<Card?> CardAsync(FavoriteKind kind, Guid id, CancellationToken cancel)
    {
        var api = signedIn.Api;
        try
        {
            switch (kind)
            {
                case FavoriteKind.Playlist:
                    return await api.Profiles[signedIn.ProfileId].Playlists[id].GetAsync(cancellationToken: cancel).OrNoneAsync() is { } playlist
                        ? Playlists.PlaylistTile.Of(playlist)?.Card
                        : null;
                case FavoriteKind.Album:
                    return await api.Music.Albums[id].GetAsync(cancellationToken: cancel).OrNoneAsync() is { } album
                        ? new Card(id.ToString(), album.Title ?? "", album.ArtistName, album.PosterUrl, CardShape.Square, Format.WatchSteps.Watched, new AlbumRoute(id))
                        : null;
                case FavoriteKind.Artist:
                    return await api.Music.Artists[id].GetAsync(cancellationToken: cancel).OrNoneAsync() is { } artist
                        ? new Card(id.ToString(), artist.Name ?? "", null, artist.PosterUrl, CardShape.Circle, Format.WatchSteps.Watched, new ArtistRoute(id))
                        : null;
                case FavoriteKind.Channel:
                    return await api.Youtube.Channels[id].GetAsync(cancellationToken: cancel).OrNoneAsync() is { } channel
                        ? new Card(id.ToString(), channel.Title ?? "", channel.VideoCount is { } n ? Format.Words.Count(n, "video") : null, channel.PosterUrl,
                            CardShape.Square, channel.WatchStep ?? Format.WatchSteps.Watched, new ChannelRoute(id))
                        : null;
                default:
                    return null;
            }
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            return null;
        }
    }
}
