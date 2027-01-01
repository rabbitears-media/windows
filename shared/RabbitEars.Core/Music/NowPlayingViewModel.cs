using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Music;

/// <summary>
/// Now playing: the song, its controls and Up next, all the player's. Its route may name a music
/// station to tune in first, once; the song's star is the only thing it reads itself.
/// </summary>
public sealed partial class NowPlayingViewModel : ScreenViewModel
{
    /// <summary>How many songs of Up next <see cref="UpNextHead"/> holds, as the TV clients list.</summary>
    public const int HeadLength = 8;

    private readonly SignedIn signedIn;
    private Guid? tune;
    private bool detailsWanted;

    public NowPlayingViewModel(SignedIn signedIn, NowPlayingRoute route, MusicPlayer player)
    {
        this.signedIn = signedIn;
        tune = route.StationId;
        Player = player;
        Player.PropertyChanged += PlayerChanged;
        Player.UpNext.CollectionChanged += UpNextChanged;
        PatchHead();
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Favorites);
        Follow(Player.OnSongChanged(Changed));
    }

    public MusicPlayer Player { get; }

    /// <summary>The first songs of Up next, for a screen with room for few.</summary>
    public ObservableCollection<QueueRow> UpNextHead { get; } = [];

    /// <summary>The song playing is starred.</summary>
    [ObservableProperty]
    public partial bool IsFavorite { get; private set; }

    public string FavoriteLabel => IsFavorite ? "Unfavorite" : "Favorite";

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteLabel));

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        if (Player.CurrentSongId is not { } song) return;
        var queue = signedIn.Sync.Queue;
        try
        {
            await (IsFavorite ? queue.DeleteFavoriteAsync(song, signedIn.ProfileId) : queue.PutFavoriteAsync(song, signedIn.ProfileId));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Player.Tell(Describe(e));
        }
    }

    /// <summary>The stream has file details: the info button shows.</summary>
    public bool OffersDetails => Player.Details.Count > 0;

    /// <summary>The art has turned over to the file details: the choice holds across songs, shown while one has them.</summary>
    public bool ShowsDetails => detailsWanted && OffersDetails;

    [RelayCommand]
    private void ToggleDetails()
    {
        if (!OffersDetails) return;
        detailsWanted = !detailsWanted;
        OnPropertyChanged(nameof(ShowsDetails));
    }

    private void PlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MusicPlayer.Details)) return;
        OnPropertyChanged(nameof(OffersDetails));
        OnPropertyChanged(nameof(ShowsDetails));
    }

    [RelayCommand]
    private void OpenArtist()
    {
        if (Player.ArtistId is { } artist) signedIn.Navigator.Go(new ArtistRoute(artist));
    }

    [RelayCommand]
    private void OpenAlbum()
    {
        if (Player.AlbumId is { } album) signedIn.Navigator.Go(new AlbumRoute(album));
    }

    private void UpNextChanged(object? sender, NotifyCollectionChangedEventArgs e) => PatchHead();

    private void PatchHead() => UpNextHead.Patch([.. Player.UpNext.Take(HeadLength)], r => r.Id);

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        if (tune is { } id)
        {
            tune = null;
            if (await StationReads.StationAsync(signedIn, id) is not { } station) throw new ApiFailure(404, "not_found", "Not available.");
            await Player.TuneAsync(station);
        }
        var (profile, song) = (signedIn.ProfileId, Player.CurrentSongId);
        IsFavorite = song is { } starred && await signedIn.Sync.Replica.ReadAsync(db => CatalogRows.IsFavorite(db, profile, starred));
    }

    public override void Dispose()
    {
        Player.PropertyChanged -= PlayerChanged;
        Player.UpNext.CollectionChanged -= UpNextChanged;
        base.Dispose();
    }
}
