using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Playlists;

/// <summary>
/// The profile's playlists, and those shared with it, a list per kind, read from the replica; a route
/// that names a kind lists only that kind's, in <see cref="Tiles"/>. A kid has only those shared with
/// them and the smart ones the server made.
/// </summary>
public sealed partial class PlaylistsViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private readonly PlaylistKind? kind;

    public PlaylistsViewModel(SignedIn signedIn, PlaylistsRoute route)
    {
        kind = route.Kind;
        this.signedIn = signedIn;
        var replica = signedIn.Sync.Replica;
        FollowReplica(replica, ReplicaGroup.Playlists);
        // A tile's watch mark counts titles this screen does not list, so any change of them may move one.
        FollowReplicaPaced(replica, ReplicaGroup.Watched, TimeSpan.FromSeconds(60), signedIn.Time);
    }

    /// <summary>The playlists of the route's kind; empty when the route names none.</summary>
    public ObservableCollection<PlaylistTile> Tiles { get; } = [];

    public ObservableCollection<PlaylistTile> Movies { get; } = [];

    public ObservableCollection<PlaylistTile> Tv { get; } = [];

    public ObservableCollection<PlaylistTile> Music { get; } = [];

    public ObservableCollection<PlaylistTile> YouTube { get; } = [];

    /// <summary>An adult makes playlists; a kid only has those shared with them.</summary>
    public bool CanCreate => signedIn.IsAdult();

    /// <summary>Why the last <see cref="CreateAsync"/> failed; null otherwise.</summary>
    [ObservableProperty]
    public partial string? CreateError { get; private set; }

    [RelayCommand]
    private void Open(PlaylistTile tile) => signedIn.Navigator.Go(tile.Card.Route);

    /// <summary>
    /// A tile's right-click menu: its playlist's own view model, read now, so the menu offers what the
    /// playlist's page does. It is never shown, so its Delete leaves this screen be; reload this screen
    /// after what the menu changes, and dispose it once the menu is done. Its Error says why a read failed.
    /// </summary>
    public async Task<PlaylistViewModel> ReadMenuAsync(PlaylistTile tile)
    {
        var menu = (PlaylistViewModel)Screens.Create(new PlaylistRoute(tile.Id), signedIn);
        await menu.ReloadAsync();
        return menu;
    }

    /// <summary>Makes an empty playlist. False for a blank name or a refusal, which <see cref="CreateError"/> words.</summary>
    public async Task<bool> CreateAsync(PlaylistKind kind, string name, CancellationToken cancel = default)
    {
        CreateError = null;
        if (string.IsNullOrWhiteSpace(name)) return false;
        try
        {
            await signedIn.Sync.Queue.CreatePlaylistAsync(signedIn.ProfileId, Guid.CreateVersion7(), Access.Truncate(name.Trim(), 100), kind);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            CreateError = Access.Say(e);
            return false;
        }
        await ReloadAsync();
        return true;
    }

    /// <summary>
    /// The rule editor for a new smart playlist of this name and kind, which makes the playlist when its
    /// rules are saved; null for a blank name.
    /// </summary>
    public SmartRulesViewModel? CreateSmartRules(PlaylistKind kind, string name) =>
        string.IsNullOrWhiteSpace(name) ? null : new SmartRulesViewModel(signedIn, SmartRulesTarget.ForNewPlaylist(name, kind));

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        var playlists = await signedIn.Sync.Replica.ReadAsync(db => PlaylistRows.Listing(db, profile, kind));
        cancel.ThrowIfCancellationRequested();
        var tiles = playlists.Select(PlaylistTile.Of).OfType<PlaylistTile>().ToList();
        if (kind is not null) Tiles.Patch(tiles, t => t.Id);
        else
        {
            List<PlaylistTile> Of(PlaylistKind of) => [.. tiles.Where(t => t.Kind == of)];
            Movies.Patch(Of(PlaylistKind.Movies), t => t.Id);
            Tv.Patch(Of(PlaylistKind.Tv), t => t.Id);
            Music.Patch(Of(PlaylistKind.Music), t => t.Id);
            YouTube.Patch(Of(PlaylistKind.Youtube), t => t.Id);
        }
    }
}
