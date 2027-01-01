using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Music;

/// <summary>An album: its songs by disc and track, Play and Shuffle, and More by its artist.</summary>
public sealed partial class AlbumViewModel : ScreenViewModel
{
    private const int MoreCount = 20;

    private readonly SignedIn signedIn;
    private readonly MusicPlayer player;
    private readonly Guid id;
    private List<MusicSong> songs = [];
    private Guid? artistId;

    public AlbumViewModel(SignedIn signedIn, AlbumRoute route, MusicPlayer player)
    {
        this.signedIn = signedIn;
        this.player = player;
        id = route.AlbumId;
        Adds = AddTarget.ByRoute(route)!;
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Library);
        Follow(signedIn.Sync.Replica.OnChange(c =>
        {
            if (c.Group == ReplicaGroup.Favorites) _ = StarsMovedAsync();
        }));
        Follow(player.OnSongChanged(() => MusicCards.MarkPlaying(Tracks, player.PlayingSongId)));
        Follow(signedIn.OnReach(() =>
        {
            OnPropertyChanged(nameof(PlaysNow));
            PlayCommand.NotifyCanExecuteChanged();
        }));
    }

    /// <summary>Play can start now: off while the album needs a server that doesn't answer.</summary>
    public bool PlaysNow => signedIn.Plays(id);

    /// <summary>What Add to playlist and Add to station add: the album.</summary>
    public AddTarget Adds { get; }

    public Guid AlbumId => id;

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>The album artist, a link to their page.</summary>
    [ObservableProperty]
    public partial string ArtistName { get; private set; } = "";

    /// <summary>"2007", or null when unknown.</summary>
    [ObservableProperty]
    public partial string? Year { get; private set; }

    /// <summary>"10 songs · 42m".</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = "";

    /// <summary>Shows the "Lossless" tag.</summary>
    [ObservableProperty]
    public partial bool Lossless { get; private set; }

    [ObservableProperty]
    public partial string? Overview { get; private set; }

    [ObservableProperty]
    public partial string? Artwork { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteLabel))]
    public partial bool IsFavorite { get; private set; }

    public string FavoriteLabel => IsFavorite ? "Unfavorite" : "Favorite";

    /// <summary>"More by Radiohead".</summary>
    [ObservableProperty]
    public partial string MoreTitle { get; private set; } = "";

    public ObservableCollection<SongRow> Tracks { get; } = [];

    /// <summary>The artist's other albums, newest first, each captioned by its year, as the desktop shows them under the songs.</summary>
    public ObservableCollection<Card> MoreByArtist { get; } = [];

    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(PlaysNow))]
    private Task PlayAsync() => songs.Count == 0 ? Task.CompletedTask : player.PlayAsync(songs, 0, Title);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ShuffleAsync() => songs.Count == 0 ? Task.CompletedTask : player.PlayAsync(songs, 0, Title, shuffled: true);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PlaySongAsync(SongRow row) =>
        player.PlayAsync(songs, Math.Max(0, songs.FindIndex(s => s.Id == row.Id)), Title);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ToggleFavoriteAsync() => StarAsync(id, IsFavorite);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task StarSongAsync(SongRow row) => StarAsync(row.Id, row.Favorite);

    /// <summary>Queues a song's star, or the album's or artist's; the replica's change marks it.</summary>
    private async Task StarAsync(Guid starred, bool on)
    {
        try
        {
            await (on ? signedIn.Sync.Queue.DeleteFavoriteAsync(starred, signedIn.ProfileId) : signedIn.Sync.Queue.PutFavoriteAsync(starred, signedIn.ProfileId));
        }
        catch (Exception e)
        {
            player.Tell(Describe(e));
        }
    }

    [RelayCommand]
    private void OpenArtist()
    {
        if (artistId is { } artist) signedIn.Navigator.Go(new ArtistRoute(artist));
    }

    [RelayCommand]
    private void Open(Card card) => signedIn.Navigator.Go(card.Route);

    /// <summary>Re-reads only the stars, so a star moves without reading the page again.</summary>
    private async Task StarsMovedAsync()
    {
        var starred = await signedIn.Sync.Replica.ReadAsync(db => CatalogRows.Favorites(db, signedIn.ProfileId));
        IsFavorite = starred.Contains(id);
        MusicCards.MarkFavorites(Tracks, starred);
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var (replica, profile) = (signedIn.Sync.Replica, signedIn.ProfileId);
        var (album, tracks, more, starred) = await replica.ReadAsync(db =>
        {
            var found = MusicRows.Albums(db, profile, new() { Id = id }).Rows.FirstOrDefault();
            return (
                found,
                // Without a sort, an album's songs come in disc and track order.
                MusicRows.Songs(db, profile, new() { AlbumId = id, Limit = MusicFilter.All }).Rows,
                found?.ArtistId is { } artist
                    ? MusicRows.Albums(db, profile, new() { ArtistId = artist, AlbumSort = MusicAlbumSort.Year, Limit = MoreCount + 1 }).Rows
                    : [],
                CatalogRows.Favorites(db, profile));
        });
        if (album is null) throw new ApiFailure(404, "not_found", "This album isn’t in the library.");
        IsFavorite = starred.Contains(id);
        songs = tracks;
        artistId = album.ArtistId;
        Title = album.Title ?? "";
        ArtistName = album.ArtistName ?? "";
        Year = album.Year?.ToString(CultureInfo.InvariantCulture);
        Line = MusicText.Songs(album.SongCount ?? songs.Count, album.DurationMs ?? songs.Sum(s => s.DurationMs ?? 0));
        Lossless = album.Lossless == true;
        Overview = album.Overview;
        Artwork = album.PosterUrl;
        MoreTitle = $"More by {ArtistName}";
        Tracks.Patch(MusicCards.Tracks(songs, player.PlayingSongId, starred), r => r.Key);
        MoreByArtist.Patch(more.Where(a => a.Id != id).Take(MoreCount).Select(a => MusicCards.Album(a, a.Year?.ToString(CultureInfo.InvariantCulture))).ToList(), c => c.Key);
    }
}
