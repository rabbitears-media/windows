using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Stations;

/// <summary>One day of the week the schedule may be chosen to keep to; Label is "Mon".</summary>
public sealed partial class DayChoice(Weekday day) : ObservableObject
{
    public Weekday Day { get; } = day;

    public string Label { get; } = day.ToString()[..3];

    [ObservableProperty]
    public partial bool IsOn { get; set; }
}

/// <summary>
/// One range of the server's day, as "HH:mm" (the server's local time, not the device's).
/// <see cref="FromTime"/> and <see cref="ToTime"/> are the same as time-of-day for a time picker.
/// </summary>
public sealed partial class TimeRangeDraft : ObservableObject
{
    private readonly Guid? stored;
    private readonly (string From, string To) was;

    public TimeRangeDraft(string from, string to, Guid? id = null)
    {
        (From, To, stored, was) = (from, to, id, (from, to));
    }

    /// <summary>The id the server gave an existing range, sent back while the range is unchanged so it keeps it.</summary>
    public Guid? Id => stored is not null && Clock.Minutes(From) == Clock.Minutes(was.From) && Clock.Minutes(To) == Clock.Minutes(was.To) ? stored : null;

    [ObservableProperty]
    public partial string From { get; set; }

    [ObservableProperty]
    public partial string To { get; set; }

    public TimeSpan FromTime
    {
        get => Clock.Parse(From);
        set => From = Clock.Format(value);
    }

    public TimeSpan ToTime
    {
        get => Clock.Parse(To);
        set => To = Clock.Format(value);
    }

    partial void OnFromChanged(string value) => OnPropertyChanged(nameof(FromTime));

    partial void OnToChanged(string value) => OnPropertyChanged(nameof(ToTime));
}

internal static class Clock
{
    /// <summary>Minutes into the day of an "HH:mm", as leniently as the server reads it.</summary>
    public static int Minutes(string clock)
    {
        var parts = clock.Split(':').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        return (parts.Length > 0 ? parts[0] : 0) * 60 + (parts.Length > 1 ? parts[1] : 0);
    }

    public static TimeSpan Parse(string clock) => TimeSpan.FromMinutes(Minutes(clock));

    public static string Format(TimeSpan time) => $"{(int)time.TotalHours % 24:00}:{time.Minutes:00}";
}

/// <summary>
/// The station editor: a new station, or its owner's changes. The kind is chosen once, when the
/// station is made. Saving an edit asks <see cref="StationText.RescheduleQuestion"/> (see
/// <see cref="AsksReschedule"/>); making one opens it, or, made for what the route adds, puts that in
/// it and closes, asking "Which edition?" first (<see cref="AsksEdition"/>) when the server will not choose.
/// </summary>
public sealed partial class StationEditViewModel : ScreenViewModel
{
    public const string KindNote = "Chosen once. Add to it from any title’s menu.";
    public const string VisibilityNote = "Only a server admin can make a station server wide.";
    public const string RatingNote = "The highest rating of what it holds. Recalculated hourly.";
    public const string TimingNote = "When each program starts after the one before ends.";
    public const string TimesNote = "Server time. A program still playing when a range ends plays to its end.";
    public const string DeleteMessage = "Its schedule and what it holds go with it. Everything stays in your libraries.";

    private readonly SignedIn signedIn;
    private readonly Guid? id;
    private Station? station;
    private AddTarget? adds;
    private Station? made;

    public StationEditViewModel(SignedIn signedIn, StationEditRoute route)
    {
        this.signedIn = signedIn;
        id = route.StationId;
        adds = id is null ? route.Adds : null;
        Days = [.. Enum.GetValues<Weekday>().Select(d => new DayChoice(d))];
        Kind = adds?.Kind ?? PlaylistKind.Movies;
        Timing = DefaultTiming(Kind);
    }

    public static IReadOnlyList<Choice<PlaylistKind>> Kinds { get; } =
    [
        new(PlaylistKind.Movies, "Movies"), new(PlaylistKind.Tv, "TV"), new(PlaylistKind.Music, "Music"), new(PlaylistKind.Youtube, "YouTube"),
    ];

    public static IReadOnlyList<Choice<StationOrder>> Orders { get; } = [new(StationOrder.Playlist, "In order"), new(StationOrder.Random, "Shuffled")];

    /// <summary>Private and Household; a server station's Server is read-only, see <see cref="IsServerWide"/>.</summary>
    public static IReadOnlyList<Choice<StationInput_visibility>> Visibilities { get; } =
        [new(StationInput_visibility.Private, "Private"), new(StationInput_visibility.Household, "Household")];

    public static IReadOnlyList<Choice<StationTiming>> Timings { get; } =
    [
        new(StationTiming.Continuous, StationText.Timing(StationTiming.Continuous)),
        new(StationTiming.Half_hour, StationText.Timing(StationTiming.Half_hour)),
        new(StationTiming.Hour, StationText.Timing(StationTiming.Hour)),
    ];

    /// <summary>The timing a new station of the kind starts with: the hour for movies, the half hour for tv, back to back for music and YouTube.</summary>
    public static StationTiming DefaultTiming(PlaylistKind kind) => kind switch
    {
        PlaylistKind.Movies => StationTiming.Hour,
        PlaylistKind.Tv => StationTiming.Half_hour,
        _ => StationTiming.Continuous,
    };

    public bool IsNew => id is null;

    /// <summary>"New station" or "Edit station".</summary>
    public string Title => IsNew ? "New station" : "Edit station";

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    /// <summary>Chosen while making the station; a new kind starts the timing over.</summary>
    [ObservableProperty]
    public partial PlaylistKind Kind { get; set; } = PlaylistKind.Movies;

    /// <summary>"Movies station": the kind of an existing station, which cannot change.</summary>
    public string KindLabel => StationText.Kind(Kind);

    [ObservableProperty]
    public partial StationOrder Order { get; set; } = StationOrder.Playlist;

    [ObservableProperty]
    public partial StationInput_visibility Visibility { get; set; } = StationInput_visibility.Private;

    /// <summary>A server station's visibility is the admin's: shown read-only as "Server", and not sent.</summary>
    [ObservableProperty]
    public partial bool IsServerWide { get; private set; }

    [ObservableProperty]
    public partial StationTiming Timing { get; set; }

    /// <summary>False is continuous (no days or times); true is the chosen <see cref="Days"/> and <see cref="Times"/>.</summary>
    [ObservableProperty]
    public partial bool ScheduleChosen { get; set; }

    public ObservableCollection<DayChoice> Days { get; }

    public ObservableCollection<TimeRangeDraft> Times { get; } = [];

    /// <summary>The station's rating as shown beside the form, "None" for a new one.</summary>
    [ObservableProperty]
    public partial string RatingLabel { get; private set; } = "None";

    [ObservableProperty]
    public partial string? NameError { get; private set; }

    [ObservableProperty]
    public partial string? KindError { get; private set; }

    /// <summary>What is wrong with the days or times, as the server words it.</summary>
    [ObservableProperty]
    public partial string? ScheduleError { get; private set; }

    /// <summary>A refusal no field is named in, or why the save or delete failed.</summary>
    [ObservableProperty]
    public partial string? FormError { get; private set; }

    [ObservableProperty]
    public partial bool Busy { get; private set; }

    /// <summary>The edit is saved: the page asks <see cref="StationText.RescheduleQuestion"/> and calls <see cref="RescheduleAsync"/> with the answer.</summary>
    [ObservableProperty]
    public partial bool AsksReschedule { get; private set; }

    /// <summary>The editions to pick from while <see cref="AsksEdition"/>.</summary>
    public ObservableCollection<EditionChoice> Editions { get; } = [];

    /// <summary>The station is made and "Which edition?" is asked of what it was made for: show <see cref="Editions"/>; <see cref="ChooseEditionCommand"/> puts it in and closes.</summary>
    [ObservableProperty]
    public partial bool AsksEdition { get; private set; }

    /// <summary>"Delete “Name”?" for the page's confirmation, which shows <see cref="DeleteMessage"/>.</summary>
    public string DeleteQuestion => $"Delete “{station?.Name}”?";

    public bool CanDelete => !IsNew && station?.Mine == true && !Busy;

    /// <summary>False once a new station is made, so another Save never makes a second one.</summary>
    public bool CanSave => !string.IsNullOrWhiteSpace(Name) && !Busy && made is null && signedIn.IsAdult();

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(CanSave));

    partial void OnBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanDelete));
    }

    partial void OnKindChanged(PlaylistKind value)
    {
        OnPropertyChanged(nameof(KindLabel));
        if (IsNew) Timing = DefaultTiming(value);
    }

    [RelayCommand]
    private void AddTimeRange() => Times.Add(new TimeRangeDraft("18:00", "22:00"));

    [RelayCommand]
    private void RemoveTimeRange(TimeRangeDraft range) => Times.Remove(range);

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        if (id is not { } stationId) return;
        var read = await signedIn.Api.Stations[stationId].GetAsync(cancellationToken: cancel)
            ?? throw new InvalidOperationException("The server sent no station.");
        station = read;
        Name = read.Name ?? "";
        Kind = read.Kind ?? PlaylistKind.Movies;
        Order = read.Order ?? StationOrder.Playlist;
        IsServerWide = read.Visibility == StationVisibility.Server;
        Visibility = read.Visibility == StationVisibility.Household ? StationInput_visibility.Household : StationInput_visibility.Private;
        Timing = read.Timing ?? DefaultTiming(Kind);
        var (days, times) = (read.Days ?? [], read.Times ?? []);
        ScheduleChosen = days.Count > 0 || times.Count > 0;
        foreach (var day in Days) day.IsOn = days.Contains(day.Day);
        Times.Clear();
        foreach (var t in times) Times.Add(new TimeRangeDraft(t.From ?? "00:00", t.To ?? "00:00", t.Id));
        RatingLabel = StationText.Rating(read);
        OnPropertyChanged(nameof(DeleteQuestion));
        OnPropertyChanged(nameof(CanDelete));
    }

    /// <summary>
    /// The server's refusal of the first range in which no program could start, word for word; null
    /// when the schedule is continuous or every range holds a start.
    /// </summary>
    public string? UnairedTimes =>
        ScheduleChosen && Times.FirstOrDefault(t => !Holds(t.From, t.To, Timing)) is { } range
            ? $"{range.From} to {range.To} holds no {StationText.TimingName(Timing)} start, so nothing would air" : null;

    /// <summary>
    /// As the server's Range.Holds: the first boundary of the timing at or after the range's start
    /// falls before its end, which at or before the start is the next day's.
    /// </summary>
    public static bool Holds(string from, string to, StationTiming timing)
    {
        var step = timing == StationTiming.Half_hour ? 30 : timing == StationTiming.Hour ? 60 : 1;
        var (start, end) = (Clock.Minutes(from), Clock.Minutes(to));
        return (start + step - 1) / step * step < (end > start ? end : end + 24 * 60);
    }

    /// <summary>The request body; null until the station has a name. A server station sends no visibility, which keeps it.</summary>
    public StationInput? Input()
    {
        var name = Name.Trim();
        if (name.Length == 0) return null;
        return new StationInput
        {
            Name = Access.Truncate(name, 100),
            Kind = Kind,
            Order = Order,
            Visibility = IsServerWide ? null : Visibility,
            Timing = Timing,
            Days = ScheduleChosen ? [.. Days.Where(d => d.IsOn).Select(d => (Weekday?)d.Day)] : [],
            Times = ScheduleChosen ? [.. Times.Select(t => new StationTimeRange { Id = t.Id, From = t.From, To = t.To })] : [],
        };
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync(CancellationToken cancel)
    {
        ClearErrors();
        if (Input() is not { } input) return;
        if (UnairedTimes is { } unaired)
        {
            ScheduleError = unaired;
            return;
        }
        Busy = true;
        try
        {
            if (id is { } existing)
            {
                await signedIn.Api.Stations[existing].PutAsync(input, cancellationToken: cancel);
                AsksReschedule = true;
            }
            else
            {
                var created = await signedIn.Api.Stations.PostAsync(input, cancellationToken: cancel);
                if (adds is null)
                {
                    signedIn.Navigator.Back();
                    if (created?.Id is { } madeId) signedIn.Navigator.Go(new StationRoute(madeId));
                    return;
                }
                made = created ?? throw new InvalidOperationException("The server sent no station.");
                await AddMadeAsync();
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Refused(e);
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Puts what the new station was made for in it as the edition picked, and closes.</summary>
    [RelayCommand]
    private async Task ChooseEditionAsync(EditionChoice edition)
    {
        if (adds is null || made is null) return;
        adds = adds with { EditionId = edition.Id };
        AsksEdition = false;
        Busy = true;
        try
        {
            await AddMadeAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            FormError = Playlists.Access.Say(e);
        }
        finally
        {
            Busy = false;
        }
    }

    private async Task AddMadeAsync()
    {
        var playlist = made?.PlaylistId ?? throw new InvalidOperationException("The server sent no station playlist.");
        if (await EntryAdd.AddAsync(signedIn, playlist, adds!) is { } editions)
        {
            Editions.Patch(editions, e => e.Id);
            AsksEdition = true;
            return;
        }
        signedIn.Navigator.Back();
    }

    /// <summary>The answer to the reschedule question: Now asks the server to rebuild the schedule, Later does nothing; either way the editor closes.</summary>
    public async Task RescheduleAsync(bool now, CancellationToken cancel = default)
    {
        AsksReschedule = false;
        try
        {
            if (now && id is { } stationId) await signedIn.Api.Stations[stationId].Reschedule.PostAsync(cancellationToken: cancel);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            FormError = Describe(e);
            return;
        }
        signedIn.Navigator.Back();
    }

    /// <summary>Deletes the station and leaves both the editor and its page; the page confirms first.</summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync(CancellationToken cancel)
    {
        ClearErrors();
        Busy = true;
        try
        {
            await signedIn.Api.Stations[id!.Value].DeleteAsync(cancellationToken: cancel);
            signedIn.Navigator.Back();
            signedIn.Navigator.Back();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            FormError = Describe(e);
        }
        finally
        {
            Busy = false;
        }
    }

    private void ClearErrors() => (NameError, KindError, ScheduleError, FormError) = (null, null, null, null);

    /// <summary>A 400's fields name the form's: "name", "kind", and "days" or "times[0].to" for the schedule.</summary>
    private void Refused(Exception failure)
    {
        var fields = Access.FieldsOf(failure);
        if (fields.Count == 0)
        {
            FormError = Playlists.Access.Say(failure);
            return;
        }
        var other = new List<string>();
        foreach (var f in fields)
        {
            switch (f.Field.TrimStart().Split(['.', '['], 2)[0])
            {
                case "name": NameError = f.Message; break;
                case "kind": KindError = f.Message; break;
                case "days" or "times": ScheduleError = f.Message; break;
                default: other.Add(f.Message); break;
            }
        }
        FormError = other.Count == 0 ? null : string.Join(' ', other);
    }
}
