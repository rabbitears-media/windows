using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>The lists a library page switches to from its own titles.</summary>
public enum ListsView { Collections, Playlists, Stations }

/// <summary>
/// The lists a Movies, TV, Music or YouTube page offers beside its own titles, and which one shows:
/// that kind's playlists and stations, and for movies the collections. Only the list in view reads
/// the replica and follows it; a hidden one reads again when it is next chosen. The page hosting it
/// shows it (<see cref="AppearAsync"/>, <see cref="Disappear"/>) and disposes it.
/// </summary>
public sealed partial class KindViews : ObservableObject, IDisposable
{
    private readonly SignedIn signedIn;
    private readonly PlaylistKind kind;
    private IDisposable? following;
    private bool shown;

    public KindViews(SignedIn signedIn, PlaylistKind kind, bool collections)
    {
        (this.signedIn, this.kind) = (signedIn, kind);
        Playlists = new PlaylistsViewModel(signedIn, new PlaylistsRoute(kind));
        Stations = new StationsViewModel(signedIn, new StationsRoute(kind));
        Collections = collections ? new CollectionsViewModel(signedIn, new CollectionsRoute()) : null;
    }

    /// <summary>The kind whose playlists and stations these are.</summary>
    public PlaylistKind Kind => kind;

    public PlaylistsViewModel Playlists { get; }

    public StationsViewModel Stations { get; }

    /// <summary>The movie collections; null for a kind that has none.</summary>
    public CollectionsViewModel? Collections { get; }

    /// <summary>Whether a Playlists view is offered: an adult always, a kid once one of the kind is listed for them; false until the page shows.</summary>
    [ObservableProperty]
    public partial bool OffersPlaylists { get; private set; }

    /// <summary>The list in view; null while the page shows its own titles.</summary>
    [ObservableProperty]
    public partial ListsView? Current { get; private set; }

    /// <summary>Puts a list in view, or the page's own titles back with null. A list that is not offered stays out.</summary>
    public void Choose(ListsView? view)
    {
        if (view == Current || (view == ListsView.Playlists && !OffersPlaylists) || (view == ListsView.Collections && Collections is null)) return;
        var left = Screen(Current);
        Current = view;
        left?.Disappear();
        if (shown) _ = Screen(view)?.AppearAsync();
    }

    /// <summary>Opens a collection's card.</summary>
    public void Open(Card card) => signedIn.Navigator.Go(card.Route);

    public async Task AppearAsync()
    {
        shown = true;
        // A kid's Playlists view follows whether any playlist is listed for them, while the page shows.
        following ??= signedIn.IsAdult() ? null : signedIn.Sync.Replica.OnChange(c =>
        {
            if (c.Group == ReplicaGroup.Playlists) _ = OfferAsync();
        });
        await Task.WhenAll(OfferAsync(), Screen(Current)?.AppearAsync() ?? Task.CompletedTask);
    }

    public void Disappear()
    {
        shown = false;
        following?.Dispose();
        following = null;
        Screen(Current)?.Disappear();
    }

    public void Dispose()
    {
        following?.Dispose();
        Playlists.Dispose();
        Stations.Dispose();
        Collections?.Dispose();
    }

    private ScreenViewModel? Screen(ListsView? view) => view switch
    {
        ListsView.Collections => Collections,
        ListsView.Playlists => Playlists,
        ListsView.Stations => Stations,
        _ => null,
    };

    private async Task OfferAsync()
    {
        if (signedIn.IsAdult())
        {
            OffersPlaylists = true;
            return;
        }
        bool offers;
        try
        {
            offers = await signedIn.Sync.Replica.ReadAsync(db => PlaylistRows.Lists(db, signedIn.ProfileId, kind));
        }
        catch (ReplicaException)
        {
            return;
        }
        OffersPlaylists = offers;
        if (!offers && Current == ListsView.Playlists) Choose(null);
    }
}
