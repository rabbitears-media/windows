using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Playlists;

/// <summary>
/// The profile's playlists, and those shared with it, a list per kind. A kid has only those shared
/// with them and the smart ones the server made. The lists are few, so every page is read.
/// </summary>
public sealed partial class PlaylistsViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;

    public PlaylistsViewModel(SignedIn signedIn, PlaylistsRoute route)
    {
        _ = route;
        this.signedIn = signedIn;
        FollowLive(signedIn.Live, EventKind.Playlist, _ => true);
        // A tile's watch mark counts titles this screen does not list, so any change of them or of a place may move one.
        Follow(signedIn.Live.On(EventKind.Watch_state, _ => Changed()));
        Follow(signedIn.Live.On(EventKind.Progress, _ => Changed()));
    }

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
            await signedIn.Api.Profiles[signedIn.ProfileId].Playlists.PostAsync(
                new PlaylistInput { Name = Access.Truncate(name.Trim(), 100), Kind = kind }, cancellationToken: cancel);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            CreateError = Describe(e);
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
        var playlists = await Access.AllAsync(async offset =>
        {
            var page = await signedIn.Api.Profiles[signedIn.ProfileId].Playlists.GetAsync(
                q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        var tiles = playlists.Select(PlaylistTile.Of).OfType<PlaylistTile>().ToList();
        List<PlaylistTile> Of(PlaylistKind kind) => [.. tiles.Where(t => t.Kind == kind)];
        Movies.Patch(Of(PlaylistKind.Movies), t => t.Id);
        Tv.Patch(Of(PlaylistKind.Tv), t => t.Id);
        Music.Patch(Of(PlaylistKind.Music), t => t.Id);
        YouTube.Patch(Of(PlaylistKind.Youtube), t => t.Id);
    }
}
