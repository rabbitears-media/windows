using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Playlists;

/// <summary>A playlist the title may be added to; Summary is "3 movies · 6h 10m".</summary>
public sealed record PlaylistChoice(Guid Id, string Name, string Summary);

/// <summary>One edition of a title; Label is "Extended · 3h 48m · 4K, 1080p".</summary>
public sealed record EditionChoice(Guid Id, string Label);

/// <summary>
/// The dialog of Add to playlist: the profile's playlists of one kind that it may add to, and a new
/// one made with the title in it. Give it the title (itemId), or the collection (collectionId, for a
/// movies playlist), as the page shows it, and the edition when the page has one chosen. A title of
/// several editions added without one asks which: see <see cref="AsksEdition"/>. A kid has nothing to
/// add to. Call <see cref="ScreenViewModel.AppearAsync"/> to load.
/// </summary>
public sealed partial class AddToPlaylistViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private readonly PlaylistKind kind;
    private readonly Guid? itemId;
    private readonly Guid? collectionId;
    private Guid? editionId;
    private PlaylistChoice? pending;

    public AddToPlaylistViewModel(SignedIn signedIn, PlaylistKind kind, Guid? itemId = null, Guid? collectionId = null, Guid? editionId = null)
    {
        this.signedIn = signedIn;
        this.kind = kind;
        this.itemId = itemId;
        this.collectionId = collectionId;
        this.editionId = editionId;
    }

    /// <summary>Playlists of the kind the profile owns or may write to, other than smart ones.</summary>
    public ObservableCollection<PlaylistChoice> Playlists { get; } = [];

    /// <summary>The editions to pick from while <see cref="AsksEdition"/>.</summary>
    public ObservableCollection<EditionChoice> Editions { get; } = [];

    /// <summary>"Which edition?" is asked: show <see cref="Editions"/>; <see cref="ChooseEditionCommand"/> finishes the add.</summary>
    [ObservableProperty]
    public partial bool AsksEdition { get; private set; }

    /// <summary>The name for <see cref="CreateCommand"/>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string NewName { get; set; } = "";

    [ObservableProperty]
    public partial bool Busy { get; private set; }

    /// <summary>The title is in: close the dialog. <see cref="Message"/> says where, "Added to Weekend".</summary>
    [ObservableProperty]
    public partial bool IsDone { get; private set; }

    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>Why the last add failed; null otherwise.</summary>
    [ObservableProperty]
    public partial string? AddError { get; private set; }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        if (!signedIn.IsAdult())
        {
            Playlists.Clear();
            return;
        }
        var all = await Access.AllAsync(async offset =>
        {
            var page = await signedIn.Api.Profiles[signedIn.ProfileId].Playlists.GetAsync(
                q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        Playlists.Patch([.. all.Where(p => p.Kind == kind && p.Smart != true && p.Access is PlaylistAccess.Owner or PlaylistAccess.Write && p.Id is not null)
            .Select(p => new PlaylistChoice(p.Id!.Value, p.Name ?? "", PlaylistText.Summary(p)))], p => p.Id);
    }

    [RelayCommand]
    private Task AddAsync(PlaylistChoice playlist) => Run(() => AddToAsync(playlist));

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync() => Run(async () =>
    {
        var made = await signedIn.Api.Profiles[signedIn.ProfileId].Playlists.PostAsync(new PlaylistInput { Name = Access.Truncate(NewName.Trim(), 100), Kind = kind });
        if (made?.Id is not { } id) throw new InvalidOperationException("The server sent no playlist.");
        await AddToAsync(new PlaylistChoice(id, made.Name ?? NewName.Trim(), ""));
    });

    private bool CanCreate() => !string.IsNullOrWhiteSpace(NewName);

    /// <summary>Adds the title as the edition picked to the playlist it was meant for.</summary>
    [RelayCommand]
    private Task ChooseEditionAsync(EditionChoice edition) => Run(async () =>
    {
        if (pending is not { } playlist) return;
        editionId = edition.Id;
        AsksEdition = false;
        await AddToAsync(playlist);
    });

    private async Task AddToAsync(PlaylistChoice playlist)
    {
        signedIn.Live.Hold(EventKind.Playlist, playlist.Id);
        try
        {
            await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[playlist.Id].Entries.PostAsync(
                new PlaylistEntryInput { ItemId = itemId, CollectionId = collectionId, EditionId = editionId });
        }
        catch (Exception e) when (e is not OperationCanceledException && editionId is null && itemId is not null && Access.FieldsOf(e).Any(f => f.Field == "editionId"))
        {
            // The title has several editions and the server will not choose.
            pending = playlist;
            await AskEditionAsync(itemId.Value);
            return;
        }
        Message = $"Added to {playlist.Name}";
        IsDone = true;
    }

    private async Task AskEditionAsync(Guid item)
    {
        var read = await signedIn.Api.Items[item].GetAsync();
        Editions.Patch([.. (read?.Editions ?? []).Where(e => e.Id is not null).Select(e => new EditionChoice(e.Id!.Value, Label(e)))], e => e.Id);
        AsksEdition = Editions.Count > 0;
        if (!AsksEdition) throw new InvalidOperationException("The server named no edition to add.");
    }

    private static string Label(Edition edition)
    {
        var qualities = (edition.Copies ?? []).Select(c => c.Quality).Where(q => !string.IsNullOrEmpty(q)).Distinct();
        var minutes = edition.RuntimeMs is { } ms ? (int)Math.Min(int.MaxValue, (ms + 30_000) / 60_000) : (int?)null;
        return Words.Join(edition.Name, minutes is null ? null : TimeText.Runtime(minutes), string.Join(", ", qualities));
    }

    private async Task Run(Func<Task> act)
    {
        AddError = null;
        Busy = true;
        try
        {
            await act();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            AddError = Describe(e);
        }
        finally
        {
            Busy = false;
        }
    }
}
