using System.Collections.ObjectModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Browse;

/// <summary>
/// The profile's favorites, a section for each kind that has any, most recently favorited first within it.
/// Songs and videos are not listed: nothing here opens one. It reads every favorite and each one it names
/// (eight at a time), so a long list takes a while.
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
    private readonly WatchReader reader;

    public FavoritesViewModel(SignedIn signedIn, FavoritesRoute _)
    {
        this.signedIn = signedIn;
        reader = new WatchReader(signedIn);
        FollowLive(signedIn.Live, EventKind.Library, _ => true);
        Follow(signedIn.Live.On(EventKind.Watch_state, _ => Changed()));
    }

    public string Title => "Favorites";

    public string EmptyText => "Nothing favorited yet.";

    public ObservableCollection<CardSection> Sections { get; } = [];

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        reader.Reset();
        var favorites = await Pages.AllAsync<Favorite>(async offset =>
        {
            var page = await signedIn.Api.Profiles[signedIn.ProfileId].Favorites.GetAsync(q =>
            {
                q.QueryParameters.Limit = 200;
                q.QueryParameters.Offset = offset;
            }, cancel);
            return (page?.Items, page?.NextOffset);
        }, cancel);

        var sections = new List<CardSection>();
        foreach (var (kind, key, title) in Order)
        {
            var ids = favorites.Where(f => f.Kind == kind && f.ItemId is not null).Select(f => f.ItemId!.Value).Distinct().ToList();
            if (ids.Count == 0) continue;
            var cards = new List<Card?>();
            if (kind is FavoriteKind.Movie or FavoriteKind.Show or FavoriteKind.Season or FavoriteKind.Episode)
            {
                var items = new List<Item?>();
                foreach (var chunk in ids.Chunk(8))
                    items.AddRange(await Task.WhenAll(chunk.Select(id => signedIn.Api.Items[id].GetAsync(cancellationToken: cancel).OrNoneAsync())));
                var found = items.OfType<Item>().Where(i => i.Id is not null).ToList();
                var marks = await reader.ReadAsync(found, cancel);
                cards.AddRange(ids.Select(id => found.FirstOrDefault(i => i.Id == id)).Select(i => i is null ? null : Cards.Item(i, marks)));
            }
            else
                foreach (var chunk in ids.Chunk(8))
                    cards.AddRange(await Task.WhenAll(chunk.Select(id => CardAsync(kind, id, cancel))));
            var list = cards.OfType<Card>().ToList();
            if (list.Count > 0) sections.Add(new CardSection(key, title, list));
        }
        Sections.Patch(sections, s => s.Key);
    }

    private async Task<Card?> CardAsync(FavoriteKind kind, Guid id, CancellationToken cancel)
    {
        var api = signedIn.Api;
        switch (kind)
        {
            case FavoriteKind.Collection:
                return await api.Collections[id].GetAsync(cancellationToken: cancel).OrNoneAsync() is { } collection ? Cards.Collection(collection) : null;
            case FavoriteKind.Playlist:
                return await api.Profiles[signedIn.ProfileId].Playlists[id].GetAsync(cancellationToken: cancel).OrNoneAsync() is { } playlist
                    ? new Card(id.ToString(), playlist.Name ?? "", Format.Words.Count(playlist.ItemCount ?? 0, "title"), playlist.PosterUrl ?? playlist.ImageUrl,
                        CardShape.Poster, playlist.WatchStep ?? Format.WatchSteps.Watched, new PlaylistRoute(id))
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
}
