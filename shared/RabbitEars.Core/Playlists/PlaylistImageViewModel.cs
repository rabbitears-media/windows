using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Stations;

namespace RabbitEars.Core.Playlists;

/// <summary>
/// Set image, for a playlist's owner: a file, one of its titles' artwork, or a link the server
/// fetches once; and Remove image while one is set. Call <see cref="ScreenViewModel.AppearAsync"/>
/// to read the titles. Each change answers true once the server has done it, else says why in
/// <see cref="ChangeError"/>; the dialog closes on true.
/// </summary>
public sealed partial class PlaylistImageViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private readonly Guid playlistId;
    private readonly Func<Task> changed;

    internal PlaylistImageViewModel(SignedIn signedIn, Guid playlistId, bool hasImage, Func<Task> changed)
    {
        this.signedIn = signedIn;
        this.playlistId = playlistId;
        this.changed = changed;
        HasImage = hasImage;
    }

    /// <summary>One is set: Remove image applies.</summary>
    public bool HasImage { get; }

    /// <summary>"Pick a title’s artwork": a poster of each title, and a backdrop of each movie, show, season or episode.</summary>
    public ObservableCollection<ArtChoice> Choices { get; } = [];

    /// <summary>"Nothing in it has artwork to pick." once read and there is none, else "".</summary>
    [ObservableProperty]
    public partial string ChoicesNote { get; private set; } = "";

    /// <summary>No change is under way: the dialog's controls take input.</summary>
    [ObservableProperty]
    public partial bool IsIdle { get; private set; } = true;

    /// <summary>Why the last change failed; null after one that succeeds.</summary>
    [ObservableProperty]
    public partial string? ChangeError { get; private set; }

    /// <summary>The artwork the entries offer, each title once; a collection offers none.</summary>
    public static List<ArtChoice> ChoicesOf(IEnumerable<PlaylistEntry> entries)
    {
        var seen = new HashSet<Guid>();
        return [.. entries.Where(e => e.ItemId is { } id && seen.Add(id)).SelectMany(e =>
        {
            var name = PlaylistText.EntryTitle(e);
            ArtChoice Of(ArtworkKind kind, string? url) =>
                new(e.ItemId!.Value, kind, $"{name}, {(kind == ArtworkKind.Backdrop ? "backdrop" : "poster")}", string.IsNullOrEmpty(url) ? null : url);
            return e.Item is { } item
                ? new[] { Of(ArtworkKind.Poster, item.PosterUrl), Of(ArtworkKind.Backdrop, item.BackdropUrl) }
                : [Of(ArtworkKind.Poster, e.Song?.PosterUrl ?? e.Album?.PosterUrl ?? e.Artist?.PosterUrl ?? e.Video?.PosterUrl ?? e.Channel?.PosterUrl)];
        })];
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var entries = await Access.AllAsync(async offset =>
        {
            var page = await Playlist.Entries.GetAsync(q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        Choices.Patch(ChoicesOf(entries), c => (c.ItemId, c.Kind));
        ChoicesNote = Choices.Count == 0 ? "Nothing in it has artwork to pick." : "";
    }

    /// <summary>The bytes of a JPEG, PNG, GIF or WebP file, which the server checks; null for a file that could not be read.</summary>
    public Task<bool> SetFileAsync(byte[]? bytes, CancellationToken cancel = default)
    {
        if (bytes is null)
        {
            ChangeError = "That file is not an image.";
            return Task.FromResult(false);
        }
        return Change(() => signedIn.Server.PutBytesAsync(
            $"/api/v2/profiles/{signedIn.ProfileId}/playlists/{playlistId}/image", bytes, "application/octet-stream", cancel));
    }

    public Task<bool> SetChoiceAsync(ArtChoice choice, CancellationToken cancel = default) => Change(() =>
        Playlist.Image.PutAsync(new CustomImageInput { ItemId = choice.ItemId, Kind = choice.Kind }, cancellationToken: cancel));

    /// <summary>False, sending nothing, for a blank link.</summary>
    public Task<bool> SetLinkAsync(string link, CancellationToken cancel = default) =>
        string.IsNullOrWhiteSpace(link) ? Task.FromResult(false) : Change(() => Playlist.Image.PutAsync(new CustomImageInput { Url = link.Trim() }, cancellationToken: cancel));

    public Task<bool> RemoveAsync(CancellationToken cancel = default) => Change(() => Playlist.Image.DeleteAsync(cancellationToken: cancel));

    private RabbitEars.Api.Profiles.Item.Playlists.Item.WithPlaylistItemRequestBuilder Playlist => signedIn.Api.Profiles[signedIn.ProfileId].Playlists[playlistId];

    // The change is the owner's own: its echo would only reload what changed reloads.
    private async Task<bool> Change(Func<Task> write)
    {
        (ChangeError, IsIdle) = (null, false);
        signedIn.Live.Hold(EventKind.Playlist, playlistId);
        try
        {
            await write();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ChangeError = Describe(e);
            return false;
        }
        finally
        {
            IsIdle = true;
        }
        await changed();
        return true;
    }
}
