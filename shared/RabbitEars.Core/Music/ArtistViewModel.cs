using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Music;

/// <summary>An artist: Play and Shuffle, the five Popular songs, and the albums newest first.</summary>
public sealed partial class ArtistViewModel : ScreenViewModel
{
    private const int PopularCount = 5;

    /// <summary>How long the page waits on the server's Popular before ranking by the plays held here.</summary>
    internal static readonly TimeSpan PopularWait = TimeSpan.FromSeconds(2);

    private readonly SignedIn signedIn;
    private readonly MusicPlayer player;
    private readonly Guid id;
    private List<MusicSong> popular = [];
    private IReadOnlySet<Guid> songIds = new HashSet<Guid>();
    private long plays;

    public ArtistViewModel(SignedIn signedIn, ArtistRoute route, MusicPlayer player)
    {
        this.signedIn = signedIn;
        this.player = player;
        id = route.ArtistId;
        Adds = AddTarget.ByRoute(route)!;
        var replica = signedIn.Sync.Replica;
        FollowReplica(replica, ReplicaGroup.Library);
        FollowReplica(replica, ReplicaGroup.Favorites, c => c.Ids?.Contains(id) != false);
        Follow(replica.OnChange(c =>
        {
            if (c.Group == ReplicaGroup.Watched && (c.Ids is not { } ids || songIds.Overlaps(ids))) _ = PlaysMovedAsync();
        }));
        Follow(player.OnSongChanged(() => MusicCards.MarkPlaying(Popular, player.PlayingSongId)));
    }

    /// <summary>What Add to playlist and Add to station add: the artist.</summary>
    public AddTarget Adds { get; }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    /// <summary>"12 albums · 140 songs · Rock".</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = "";

    [ObservableProperty]
    public partial string? Overview { get; private set; }

    [ObservableProperty]
    public partial string? Artwork { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteLabel))]
    public partial bool IsFavorite { get; private set; }

    public string FavoriteLabel => IsFavorite ? "Unfavorite" : "Favorite";

    /// <summary>The songs most played across the server's profiles, numbered by rank.</summary>
    public ObservableCollection<SongRow> Popular { get; } = [];

    /// <summary>The artist's albums, newest first, each captioned by its year.</summary>
    public ObservableCollection<Card> Albums { get; } = [];

    /// <summary>Every song of the artist, album by album, oldest album first.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PlayAsync() => PlayAllAsync(shuffled: false);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ShuffleAsync() => PlayAllAsync(shuffled: true);

    /// <summary>Plays Popular from the row.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PlaySongAsync(SongRow row) =>
        player.PlayAsync(popular, Math.Max(0, popular.FindIndex(s => s.Id == row.Id)), Name);

    /// <summary>Queues the star: the replica takes it at once, which reloads the page.</summary>
    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        try
        {
            await (IsFavorite ? signedIn.Sync.Queue.DeleteFavoriteAsync(id, signedIn.ProfileId) : signedIn.Sync.Queue.PutFavoriteAsync(id, signedIn.ProfileId));
        }
        catch (Exception e)
        {
            player.Tell(Describe(e));
        }
    }

    [RelayCommand]
    private void Open(Card card) => signedIn.Navigator.Go(card.Route);

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var (replica, profile) = (signedIn.Sync.Replica, signedIn.ProfileId);
        var served = ServedPopularAsync(cancel);
        var (shown, albums, ids, held, count, starred) = await replica.ReadAsync(db =>
        {
            var songs = MusicRows.SongIds(db, profile, new() { ArtistId = id });
            return (
                MusicRows.Artists(db, profile, new() { Id = id }).Rows.FirstOrDefault(),
                MusicRows.Albums(db, profile, new() { ArtistId = id, AlbumSort = MusicAlbumSort.Year, Limit = MusicFilter.All }).Rows,
                songs.ToHashSet(),
                MusicRows.Songs(db, profile, new() { ArtistId = id, SongSort = MusicSongSort.Popular, Limit = PopularCount }).Rows,
                MusicRows.Plays(db, profile, songs),
                CatalogRows.IsFavorite(db, profile, id));
        });
        if (shown is null) throw new ApiFailure(404, "not_found", "This artist isn’t in the library.");
        IsFavorite = starred;
        (songIds, plays) = (ids, count);
        Name = shown.Name ?? "";
        Line = Words.Join(Words.Count(shown.AlbumCount ?? 0, "album"), Words.Count(shown.SongCount ?? 0, "song"), shown.Genres?.FirstOrDefault()?.Name);
        Overview = shown.Overview;
        Artwork = shown.PosterUrl;
        popular = await served ?? held;
        var playing = player.PlayingSongId;
        Popular.Patch(popular.Select((s, i) => MusicCards.Song(s, MusicCards.Number(i + 1), null, playing)).ToList(), r => r.Key);
        Albums.Patch(albums.Select(a => MusicCards.Album(a, a.Year?.ToString(CultureInfo.InvariantCulture))).ToList(), c => c.Key);
    }

    /// <summary>The server's Popular, counted over every profile; null once the wait passes or the call fails.</summary>
    private async Task<List<MusicSong>?> ServedPopularAsync(CancellationToken cancel)
    {
        using var call = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        try
        {
            var top = signedIn.Api.Music.Songs.GetAsync(q =>
            {
                (q.QueryParameters.ArtistId, q.QueryParameters.Sort, q.QueryParameters.Limit) = (id, MusicSongSort.Popular, PopularCount);
            }, call.Token);
            var wait = Task.Delay(PopularWait, signedIn.Time, cancel);
            if (await Task.WhenAny(top, wait) != top) return null;
            return (await top)?.Items;
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            await call.CancelAsync();
        }
    }

    /// <summary>A watch change to the artist's songs moves Popular only once their plays sum differently.</summary>
    private async Task PlaysMovedAsync()
    {
        var (replica, profile) = (signedIn.Sync.Replica, signedIn.ProfileId);
        var ids = songIds;
        if (await replica.ReadAsync(db => MusicRows.Plays(db, profile, ids)) != plays) Changed();
    }

    private async Task PlayAllAsync(bool shuffled)
    {
        List<MusicSong> songs;
        try
        {
            var (replica, profile) = (signedIn.Sync.Replica, signedIn.ProfileId);
            songs = await replica.ReadAsync(db => MusicRows.Songs(db, profile, new() { ArtistId = id, AlbumsOldestFirst = true, Limit = MusicFilter.All }).Rows);
        }
        catch (Exception e)
        {
            player.Tell(Describe(e));
            return;
        }
        if (songs.Count > 0) await player.PlayAsync(songs, 0, Name, shuffled: shuffled);
    }
}
