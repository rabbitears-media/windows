using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Stations;

/// <summary>
/// The stations the profile may see, a list per kind with what is on each. The stations are few, so
/// every page is read; a station event reloads it.
/// </summary>
public sealed partial class StationsViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;

    public StationsViewModel(SignedIn signedIn, StationsRoute route)
    {
        _ = route;
        this.signedIn = signedIn;
        FollowLive(signedIn.Live, EventKind.Station, _ => true);
    }

    public ObservableCollection<StationTile> Movies { get; } = [];

    public ObservableCollection<StationTile> Tv { get; } = [];

    public ObservableCollection<StationTile> Music { get; } = [];

    public ObservableCollection<StationTile> YouTube { get; } = [];

    /// <summary>An adult makes stations; a kid only watches.</summary>
    public bool CanCreate => signedIn.IsAdult();

    [RelayCommand]
    private void Create() => signedIn.Navigator.Go(new StationEditRoute(null));

    [RelayCommand]
    private void Open(StationTile tile) => signedIn.Navigator.Go(tile.Card.Route);

    [RelayCommand]
    private void TuneIn(StationTile tile) => signedIn.Navigator.Go(new StationPlayerRoute(tile.Id));

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var stations = await Access.AllAsync(async offset =>
        {
            var page = await signedIn.Api.Stations.GetAsync(q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        var (zone, now) = (signedIn.Time.LocalTimeZone, signedIn.Time.GetUtcNow());
        var tiles = stations.Select(s => (Kind: s.Kind, Tile: StationTile.Of(s, zone, now))).Where(t => t.Tile is not null).ToList();
        List<StationTile> Of(PlaylistKind kind) => [.. tiles.Where(t => t.Kind == kind).Select(t => t.Tile!)];
        Movies.Patch(Of(PlaylistKind.Movies), t => t.Id);
        Tv.Patch(Of(PlaylistKind.Tv), t => t.Id);
        Music.Patch(Of(PlaylistKind.Music), t => t.Id);
        YouTube.Patch(Of(PlaylistKind.Youtube), t => t.Id);
    }
}
