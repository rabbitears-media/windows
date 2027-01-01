using System.Collections.ObjectModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>
/// The profile's favorites, a section for each kind that has any, most recently favorited first within it.
/// Songs and videos are not listed: nothing here opens one. Everything is read from the replica; it
/// reads again on a star, library or playlist change, and on a watch change naming a starred title or
/// a movie of a starred collection.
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
        var (starred, titles, marks, collections, movies, others) = await signedIn.Sync.Replica.ReadAsync(db =>
        {
            var stars = CatalogRows.Starred(db, profile);
            var items = ReplicaRows.ItemsByIds(db, profile,
                stars.Where(s => s.Kind is FavoriteKind.Movie or FavoriteKind.Show or FavoriteKind.Season or FavoriteKind.Episode).Select(s => s.Id));
            var kept = stars.Where(s => s.Kind == FavoriteKind.Collection).Select(s => s.Id).ToHashSet();
            return (stars, items.ToDictionary(i => i.Id!.Value), ReplicaMarks.Read(db, profile, items),
                CatalogRows.Collections(db, profile).Where(c => kept.Contains(c.Id!.Value)).ToDictionary(c => c.Id!.Value),
                db.Rows($"SELECT item_id FROM collection_movie WHERE {ReplicaRows.InIds("collection_id", "?1")}", r => ReplicaRows.Id(r, "item_id")!.Value, ReplicaRows.Json(kept)),
                Others(db, profile, stars));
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
                cards.AddRange(ids.Select(id => others.GetValueOrDefault(id)));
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

    /// <summary>The cards of the starred playlists, albums, artists and channels the profile reaches, by id.</summary>
    private static Dictionary<Guid, Card> Others(Microsoft.Data.Sqlite.SqliteConnection db, Guid profile, List<(Guid Id, FavoriteKind Kind)> stars)
    {
        List<Guid> Of(FavoriteKind kind) => [.. stars.Where(s => s.Kind == kind).Select(s => s.Id)];
        var only = (FavoriteKind kind) => new MusicFilter { Only = Of(kind), Limit = MusicFilter.All };
        var cards = new List<Card?>();
        cards.AddRange(Of(FavoriteKind.Playlist).Select(id => PlaylistRows.One(db, profile, id) is { } p ? Playlists.PlaylistTile.Of(p)?.Card : null));
        cards.AddRange(MusicRows.Albums(db, profile, only(FavoriteKind.Album)).Rows.Select(a =>
            new Card(a.Id!.Value.ToString(), a.Title ?? "", a.ArtistName, a.PosterUrl, CardShape.Square, Format.WatchSteps.Watched, new AlbumRoute(a.Id.Value))));
        cards.AddRange(MusicRows.Artists(db, profile, only(FavoriteKind.Artist)).Rows.Select(a =>
            new Card(a.Id!.Value.ToString(), a.Name ?? "", null, a.PosterUrl, CardShape.Circle, Format.WatchSteps.Watched, new ArtistRoute(a.Id.Value))));
        cards.AddRange(Of(FavoriteKind.Channel).Select(id => YouTubeRows.Channels(db, profile, id: id).FirstOrDefault() is { } c
            ? new Card(id.ToString(), c.Title ?? "", c.VideoCount is { } n ? Format.Words.Count(n, "video") : null, c.PosterUrl,
                CardShape.Square, c.WatchStep ?? Format.WatchSteps.Watched, new ChannelRoute(id))
            : null));
        return cards.OfType<Card>().ToDictionary(c => Guid.Parse(c.Key));
    }
}
