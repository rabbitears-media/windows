using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Stations;

/// <summary>One of the profile's own stations a title may be added to; VisibilityLabel is "Private", "Household" or "Server".</summary>
public sealed record StationChoice(Guid Id, Guid PlaylistId, string Name, string VisibilityLabel)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Name, VisibilityLabel]);
}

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
    private AddTarget target;
    private StationChoice? pending;

    public AddToStationViewModel(SignedIn signedIn, PlaylistKind kind, Guid? itemId = null, Guid? collectionId = null, Guid? editionId = null)
        : this(signedIn, new AddTarget(kind, itemId, collectionId, editionId))
    {
    }

    public AddToStationViewModel(SignedIn signedIn, AddTarget target)
    {
        this.signedIn = signedIn;
        this.target = target;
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
        var all = await StationReads.ReadAsync(signedIn, db =>
            StationRows.Stations(db, signedIn.ProfileId, signedIn.Time.GetUtcNow(), signedIn.ServerZone, target.Kind, onAir: false)) ?? [];
        Stations.Patch([.. all.Where(s => s.Mine == true && s.Smart != true && s.Id is not null && s.PlaylistId is not null)
            .Select(s => new StationChoice(s.Id!.Value, s.PlaylistId!.Value, s.Name ?? "", StationText.Visibility(s.Visibility)))], s => s.Id);
    }

    [RelayCommand]
    private Task AddAsync(StationChoice station) => Run(() => AddToAsync(station));

    /// <summary>New station…: the station editor, made for the title, which goes in once the station is made.</summary>
    [RelayCommand]
    private void NewStation() => signedIn.Navigator.Go(new StationEditRoute(null, target));

    /// <summary>Adds the title as the edition picked to the station it was meant for.</summary>
    [RelayCommand]
    private Task ChooseEditionAsync(EditionChoice edition) => Run(async () =>
    {
        if (pending is not { } station) return;
        target = target with { EditionId = edition.Id };
        AsksEdition = false;
        await AddToAsync(station);
    });

    /// <summary>Queues a rebuild of the schedule: what is on finishes, then the new schedule starts.</summary>
    [RelayCommand]
    private Task RescheduleNowAsync() => Run(async () =>
    {
        if (pending is not { } station) return;
        await signedIn.Sync.Queue.RescheduleStationAsync(station.Id, signedIn.ProfileId);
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
        if (await StationReads.AddAsync(signedIn, station.PlaylistId, target) is { } editions)
        {
            Editions.Patch(editions, e => e.Id);
            AsksEdition = true;
            return;
        }
        Message = $"Added to {station.Name}";
        AsksReschedule = true;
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
            AddError = Playlists.Access.Say(e);
        }
        finally
        {
            Busy = false;
        }
    }
}
