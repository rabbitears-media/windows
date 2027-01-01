using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Playlists;

/// <summary>A playlist the title may be added to; Summary is "3 movies · 6h 10m".</summary>
public sealed record PlaylistChoice(Guid Id, string Name, string Summary)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Name, Summary]);
}

/// <summary>One edition of a title; Label is "Extended · 3h 48m · 4K, 1080p".</summary>
public sealed record EditionChoice(Guid Id, string Label)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Label;
}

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
    private AddTarget target;
    private PlaylistChoice? pending;

    public AddToPlaylistViewModel(SignedIn signedIn, PlaylistKind kind, Guid? itemId = null, Guid? collectionId = null, Guid? editionId = null)
        : this(signedIn, new AddTarget(kind, itemId, collectionId, editionId))
    {
    }

    public AddToPlaylistViewModel(SignedIn signedIn, AddTarget target)
    {
        this.signedIn = signedIn;
        this.target = target;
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
        var profile = signedIn.ProfileId;
        var kind = target.Kind;
        var all = await signedIn.Sync.Replica.ReadAsync(db => PlaylistRows.Listing(db, profile, kind));
        Playlists.Patch([.. all.Where(p => p.Smart != true && p.Access is PlaylistAccess.Owner or PlaylistAccess.Write && p.Id is not null)
            .Select(p => new PlaylistChoice(p.Id!.Value, p.Name ?? "", PlaylistText.Summary(p)))], p => p.Id);
    }

    [RelayCommand]
    private Task AddAsync(PlaylistChoice playlist) => Run(() => AddToAsync(playlist));

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync() => Run(async () =>
    {
        var (id, name) = (Guid.CreateVersion7(), Access.Truncate(NewName.Trim(), 100));
        await signedIn.Sync.Queue.CreatePlaylistAsync(signedIn.ProfileId, id, name, target.Kind);
        await AddToAsync(new PlaylistChoice(id, name, ""));
    });

    private bool CanCreate() => !string.IsNullOrWhiteSpace(NewName);

    /// <summary>Adds the title as the edition picked to the playlist it was meant for.</summary>
    [RelayCommand]
    private Task ChooseEditionAsync(EditionChoice edition) => Run(async () =>
    {
        if (pending is not { } playlist) return;
        target = target with { EditionId = edition.Id };
        AsksEdition = false;
        await AddToAsync(playlist);
    });

    private async Task AddToAsync(PlaylistChoice playlist)
    {
        if (await EntryAdd.AddAsync(signedIn, playlist.Id, target) is { } editions)
        {
            pending = playlist;
            Editions.Patch(editions, e => e.Id);
            AsksEdition = true;
            return;
        }
        Message = $"Added to {playlist.Name}";
        IsDone = true;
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
            AddError = Access.Say(e);
        }
        finally
        {
            Busy = false;
        }
    }
}
