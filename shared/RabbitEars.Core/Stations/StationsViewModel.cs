using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Stations;

/// <summary>
/// The stations the profile may see, a list per kind with what is on each, read from the replica; a
/// route that names a kind lists only that kind's, in <see cref="Tiles"/>. A change to a station's
/// rows, or a program starting or ending, reads them again.
/// </summary>
public sealed partial class StationsViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private readonly ProgramWake wake;
    private readonly PlaylistKind? kind;

    public StationsViewModel(SignedIn signedIn, StationsRoute route)
    {
        kind = route.Kind;
        this.signedIn = signedIn;
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Stations);
        Follow(wake = new ProgramWake(signedIn.Time, Changed));
    }

    /// <summary>The stations of the route's kind; empty when the route names none.</summary>
    public ObservableCollection<StationTile> Tiles { get; } = [];

    public ObservableCollection<StationTile> Movies { get; } = [];

    public ObservableCollection<StationTile> Tv { get; } = [];

    public ObservableCollection<StationTile> Music { get; } = [];

    public ObservableCollection<StationTile> YouTube { get; } = [];

    /// <summary>An adult makes stations; a kid only watches.</summary>
    public bool CanCreate => signedIn.IsAdult();

    [RelayCommand]
    private void Create() => signedIn.Navigator.Go(new StationEditRoute(null, Kind: kind));

    [RelayCommand]
    private void Open(StationTile tile) => signedIn.Navigator.Go(tile.Card.Route);

    [RelayCommand]
    private void TuneIn(StationTile tile) => signedIn.Navigator.Go(StationText.TuneIn(tile.Id, tile.IsMusic));

    /// <summary>A hidden screen waits on no clock; it reads again when it is shown.</summary>
    public override void Disappear()
    {
        base.Disappear();
        wake.Stop();
        Changed();
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var (zone, now) = (signedIn.Time.LocalTimeZone, signedIn.Time.GetUtcNow());
        var stations = await StationReads.ReadAsync(signedIn, db => StationRows.Stations(db, signedIn.ProfileId, now, signedIn.ServerZone, kind)) ?? [];
        var tiles = stations.Select(s => (Kind: s.Kind, Tile: StationTile.Of(s, zone, now))).Where(t => t.Tile is not null).ToList();
        if (kind is not null) Tiles.Patch([.. tiles.Select(t => t.Tile!)], t => t.Id);
        else
        {
            List<StationTile> Of(PlaylistKind of) => [.. tiles.Where(t => t.Kind == of).Select(t => t.Tile!)];
            Movies.Patch(Of(PlaylistKind.Movies), t => t.Id);
            Tv.Patch(Of(PlaylistKind.Tv), t => t.Id);
            Music.Patch(Of(PlaylistKind.Music), t => t.Id);
            YouTube.Patch(Of(PlaylistKind.Youtube), t => t.Id);
        }
        wake.Arm(stations.Select(s => s.OnAir));
    }
}
