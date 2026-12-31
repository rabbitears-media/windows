using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Stations;

/// <summary>One of the profile's own stations a title may be added to; VisibilityLabel is "Private", "Household" or "Server".</summary>
public sealed record StationChoice(Guid Id, Guid PlaylistId, string Name, string VisibilityLabel);

/// <summary>
/// The dialog of Add to station: the profile's own stations of one kind whose rules do not choose what
/// they play. Give it the title (itemId), or the collection (collectionId, for a movies station), as the
/// page shows it, and the edition when the page has one chosen; it goes into the station's own playlist.
/// A title of several editions added without one asks which: see <see cref="AsksEdition"/>. Once added it
/// asks <see cref="StationText.RescheduleQuestion"/> (<see cref="AsksReschedule"/>); either answer ends
/// with <see cref="IsDone"/>. A kid owns no stations. Call <see cref="ScreenViewModel.AppearAsync"/> to load.
/// </summary>
public sealed partial class AddToStationViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private readonly PlaylistKind kind;
    private readonly Guid? itemId;
    private readonly Guid? collectionId;
    private Guid? editionId;
    private StationChoice? pending;

    public AddToStationViewModel(SignedIn signedIn, PlaylistKind kind, Guid? itemId = null, Guid? collectionId = null, Guid? editionId = null)
    {
        this.signedIn = signedIn;
        this.kind = kind;
        this.itemId = itemId;
        this.collectionId = collectionId;
        this.editionId = editionId;
    }

    public ObservableCollection<StationChoice> Stations { get; } = [];

    /// <summary>The editions to pick from while <see cref="AsksEdition"/>.</summary>
    public ObservableCollection<EditionChoice> Editions { get; } = [];

    /// <summary>"Which edition?" is asked: show <see cref="Editions"/>; <see cref="ChooseEditionCommand"/> finishes the add.</summary>
    [ObservableProperty]
    public partial bool AsksEdition { get; private set; }

    /// <summary>The title is in: ask <see cref="StationText.RescheduleQuestion"/> with <see cref="StationText.RescheduleAnswers"/>, answered by <see cref="RescheduleNowCommand"/> or <see cref="RescheduleLaterCommand"/>.</summary>
    [ObservableProperty]
    public partial bool AsksReschedule { get; private set; }

    [ObservableProperty]
    public partial bool Busy { get; private set; }

    /// <summary>The title is in and the question answered: close the dialog. <see cref="Message"/> says where, "Added to Friday Frights".</summary>
    [ObservableProperty]
    public partial bool IsDone { get; private set; }

    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>Why the last add or reschedule failed; null otherwise.</summary>
    [ObservableProperty]
    public partial string? AddError { get; private set; }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        if (!signedIn.IsAdult())
        {
            Stations.Clear();
            return;
        }
        var all = await Access.AllAsync(async offset =>
        {
            var page = await signedIn.Api.Stations.GetAsync(q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        Stations.Patch([.. all.Where(s => s.Mine == true && s.Kind == kind && s.Smart != true && s.Id is not null && s.PlaylistId is not null)
            .Select(s => new StationChoice(s.Id!.Value, s.PlaylistId!.Value, s.Name ?? "", StationText.Visibility(s.Visibility)))], s => s.Id);
    }

    [RelayCommand]
    private Task AddAsync(StationChoice station) => Run(() => AddToAsync(station));

    /// <summary>Adds the title as the edition picked to the station it was meant for.</summary>
    [RelayCommand]
    private Task ChooseEditionAsync(EditionChoice edition) => Run(async () =>
    {
        if (pending is not { } station) return;
        editionId = edition.Id;
        AsksEdition = false;
        await AddToAsync(station);
    });

    /// <summary>The server rebuilds the schedule: what is on finishes, then the new schedule starts.</summary>
    [RelayCommand]
    private Task RescheduleNowAsync() => Run(async () =>
    {
        if (pending is not { } station) return;
        await signedIn.Api.Stations[station.Id].Reschedule.PostAsync();
        Finish();
    });

    [RelayCommand]
    private void RescheduleLater() => Finish();

    private void Finish()
    {
        AsksReschedule = false;
        IsDone = true;
    }

    private async Task AddToAsync(StationChoice station)
    {
        pending = station;
        try
        {
            await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[station.PlaylistId].Entries.PostAsync(
                new PlaylistEntryInput { ItemId = itemId, CollectionId = collectionId, EditionId = editionId });
        }
        catch (Exception e) when (e is not OperationCanceledException && editionId is null && itemId is not null && Access.FieldsOf(e).Any(f => f.Field == "editionId"))
        {
            // The title has several editions and the server will not choose.
            await AskEditionAsync(itemId.Value);
            return;
        }
        Message = $"Added to {station.Name}";
        AsksReschedule = true;
    }

    private async Task AskEditionAsync(Guid item)
    {
        var read = await signedIn.Api.Items[item].GetAsync();
        Editions.Patch([.. (read?.Editions ?? []).Where(e => e.Id is not null).Select(e => new EditionChoice(e.Id!.Value, Label(e)))], e => e.Id);
        AsksEdition = Editions.Count > 0;
        if (!AsksEdition) throw new InvalidOperationException("The server named no edition to add.");
    }

    // shortcut: the same words as AddToPlaylistViewModel's Which edition?; share them when Playlists/ settles.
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
