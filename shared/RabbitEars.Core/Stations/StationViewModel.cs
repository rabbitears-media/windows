using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Stations;

/// <summary>One program of today's schedule. Time is the device's local "4:00 PM"; Length "1h 54m".</summary>
public sealed record ProgramRow(string Key, string Time, string Title, string Length, bool IsOnNow, bool IsPast)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Time, Title, Length]);
}

/// <summary>One title's artwork the owner may pick as the station's image.</summary>
public sealed record ArtChoice(Guid ItemId, ArtworkKind Kind, string Label, string? Artwork)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Label;
}

/// <summary>
/// A station: what is on, today's schedule, tuning in, and for its owner editing, rules and its
/// image. Read from the replica; a change to the stations' rows, or a program starting or ending,
/// reads it again. Call <see cref="Tick"/> every 30 s while shown so the on-now marks and "left" move.
/// </summary>
public sealed partial class StationViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private readonly Guid id;
    private readonly ProgramWake wake;
    private Station? station;
    private List<StationProgram> programs = [];

    public StationViewModel(SignedIn signedIn, StationRoute route)
    {
        this.signedIn = signedIn;
        id = route.StationId;
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Stations);
        Follow(wake = new ProgramWake(signedIn.Time, Changed));
        Follow(signedIn.OnReach(() => OnPropertyChanged(nameof(Online))));
    }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    /// <summary>"Movies station".</summary>
    [ObservableProperty]
    public partial string KindLabel { get; private set; } = "";

    /// <summary>The highest rating of what it holds, else "None".</summary>
    [ObservableProperty]
    public partial string RatingLabel { get; private set; } = "";

    /// <summary>"Private", "Household" or "Server".</summary>
    [ObservableProperty]
    public partial string VisibilityLabel { get; private set; } = "";

    /// <summary>"Shuffled" or "In order".</summary>
    [ObservableProperty]
    public partial string OrderLabel { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsSmart { get; private set; }

    /// <summary>A square tile for music, else landscape: how the identity image is drawn.</summary>
    [ObservableProperty]
    public partial bool IsMusic { get; private set; }

    /// <summary>Server-relative URL of the owner's image; null draws the station's identity from its name.</summary>
    [ObservableProperty]
    public partial string? ImageUrl { get; private set; }

    /// <summary>"On now: X, 40m left." then, on a second line, "Next: Y at 4:00 PM."; or when it is back.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>"Nothing scheduled today." while the schedule is empty, else "".</summary>
    [ObservableProperty]
    public partial string ScheduleNote { get; private set; } = "";

    /// <summary>The owner, an adult, edits the station, sets its rules and its image.</summary>
    [ObservableProperty]
    public partial bool CanEdit { get; private set; }

    /// <summary>Not known offline: the rules, which need the server, may be opened.</summary>
    public bool Online => !signedIn.Offline;

    /// <summary>"Edit rules…" while rules choose what it plays, else "Use rules…".</summary>
    [ObservableProperty]
    public partial string RulesLabel { get; private set; } = "Use rules…";

    /// <summary>Why the last change of the image failed; null otherwise.</summary>
    [ObservableProperty]
    public partial string? ImageError { get; private set; }

    public ObservableCollection<ProgramRow> Programs { get; } = [];

    /// <summary>Titles of the station's playlist whose artwork may be its image; read by <see cref="LoadArtChoicesAsync"/>.</summary>
    public ObservableCollection<ArtChoice> ArtChoices { get; } = [];

    /// <summary>"Nothing in it has artwork to pick." once <see cref="LoadArtChoicesAsync"/> has read and found none, else "".</summary>
    [ObservableProperty]
    public partial string ArtNote { get; private set; } = "";

    /// <summary>No image change is under way: the image dialog's controls take input.</summary>
    [ObservableProperty]
    public partial bool ImageIdle { get; private set; } = true;

    /// <summary>Asked first when the station does not use rules yet, as they replace its titles.</summary>
    public const string UseRulesQuestion = "Use rules for this station?";

    public const string UseRulesWarning = "Replaces this station’s titles with those the rules match.";

    /// <summary>True when asking <see cref="UseRulesQuestion"/> must come before opening the rules.</summary>
    public bool RulesNeedConfirmation => station?.Smart != true;

    [RelayCommand]
    private void TuneIn() => signedIn.Navigator.Go(StationText.TuneIn(id, station?.Kind == PlaylistKind.Music));

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Edit() => signedIn.Navigator.Go(new StationEditRoute(id));

    /// <summary>The dialog for the station's rules; null until the station is read, for anyone but its owner, and offline.</summary>
    public SmartRulesViewModel? CreateRulesEditor() =>
        station is { PlaylistId: not null, Kind: not null } && CanEdit && Online ? new SmartRulesViewModel(signedIn, SmartRulesTarget.ForStation(station)) : null;

    /// <summary>Recomputes what depends on the clock: the on-now marks and the "left". No network.</summary>
    public void Tick() => Render();

    /// <summary>A hidden screen waits on no clock; it reads again when it is shown.</summary>
    public override void Disappear()
    {
        base.Disappear();
        wake.Stop();
        Changed();
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var (now, zone) = (signedIn.Time.GetUtcNow(), signedIn.ServerZone);
        var read = await StationReads.ReadAsync(signedIn, db => (Station: StationRows.Get(db, signedIn.ProfileId, id, now, zone),
            Today: StationRows.Schedule(db, signedIn.ProfileId, id, now, zone)));
        if (read.Station is not { } found || read.Today is not { } today) throw new ApiFailure(404, "not_found", "Not available.");
        station = found;
        programs = [.. today.Where(p => p.StartsAt is not null && p.EndsAt is not null)];
        Render();
        wake.Arm([found.OnAir]);
    }

    private void Render()
    {
        if (station is not { } s) return;
        var (zone, now) = (signedIn.Time.LocalTimeZone, signedIn.Time.GetUtcNow());
        var kind = s.Kind;
        Name = s.Name ?? "";
        KindLabel = StationText.Kind(kind);
        RatingLabel = StationText.Rating(s);
        VisibilityLabel = StationText.Visibility(s.Visibility);
        OrderLabel = StationText.Order(s.Order);
        IsSmart = s.Smart == true;
        IsMusic = kind == PlaylistKind.Music;
        ImageUrl = string.IsNullOrEmpty(s.ImageUrl) ? null : s.ImageUrl;
        CanEdit = s.Mine == true && signedIn.IsAdult();
        RulesLabel = IsSmart ? "Edit rules…" : "Use rules…";
        EditCommand.NotifyCanExecuteChanged();
        Summary = s.OnAir is { } onAir && kind is { } k ? StationText.Summary(onAir, k, zone, now) : "";
        Programs.Patch([.. programs.Select(p => Row(p, zone, now))], r => r.Key);
        ScheduleNote = programs.Count == 0 ? "Nothing scheduled today." : "";
    }

    private static ProgramRow Row(StationProgram p, TimeZoneInfo zone, DateTimeOffset now)
    {
        var (starts, ends) = (p.StartsAt!.Value, p.EndsAt!.Value);
        var minutes = (int)Math.Min(int.MaxValue, ((p.DurationMs ?? 0) + 30_000) / 60_000);
        return new ProgramRow($"{starts.ToUnixTimeMilliseconds()}/{p.ItemId}", StationText.Time(starts, zone), StationText.Title(p),
            TimeText.Runtime(minutes), starts <= now && now < ends, ends <= now);
    }

    /// <summary>Sets the station's image to the one a link names, which the server fetches once. False, sending nothing, for a blank link.</summary>
    public Task<bool> SetImageFromLinkAsync(string link, CancellationToken cancel = default) =>
        string.IsNullOrWhiteSpace(link)
            ? Task.FromResult(false)
            : ChangeImage(() => signedIn.Api.Stations[id].Image.PutAsync(new CustomImageInput { Url = link.Trim() }, cancellationToken: cancel));

    /// <summary>Sets the station's image to a title's artwork, as <see cref="ArtChoices"/> lists.</summary>
    public Task<bool> SetImageFromChoiceAsync(ArtChoice choice, CancellationToken cancel = default) =>
        ChangeImage(() => signedIn.Api.Stations[id].Image.PutAsync(new CustomImageInput { ItemId = choice.ItemId, Kind = choice.Kind }, cancellationToken: cancel));

    /// <summary>Sets the station's image to a file's bytes; the server takes a JPEG, PNG, GIF or WebP image. Null is a file that could not be read.</summary>
    public Task<bool> SetImageFromFileAsync(byte[]? bytes, string contentType, CancellationToken cancel = default)
    {
        if (bytes is null)
        {
            ImageError = "That file is not an image.";
            return Task.FromResult(false);
        }
        return ChangeImage(async () =>
        {
            await signedIn.Server.PutBytesAsync($"/api/v2/stations/{id}/image", bytes, contentType, cancel);
            return null;
        });
    }

    [RelayCommand]
    private Task RemoveImageAsync() => ChangeImage(async () =>
    {
        await signedIn.Api.Stations[id].Image.DeleteAsync();
        return null;
    });

    /// <summary>
    /// Starts the image dialog afresh: forgets the last error and reads the artwork the station's
    /// playlist offers, as <see cref="PlaylistImageViewModel.ChoicesOf"/> lists it; none from a
    /// playlist the profile does not reach.
    /// </summary>
    public async Task LoadArtChoicesAsync(CancellationToken cancel = default)
    {
        ImageError = null;
        if (station?.PlaylistId is { } playlist)
        {
            var profile = signedIn.ProfileId;
            var entries = await signedIn.Sync.Replica.ReadAsync(db =>
                PlaylistRows.Reaches(db, profile, playlist) ? PlaylistRows.Entries(db, profile, playlist) : []);
            ArtChoices.Patch(PlaylistImageViewModel.ChoicesOf(entries), c => (c.ItemId, c.Kind));
        }
        ArtNote = ArtChoices.Count == 0 ? "Nothing in it has artwork to pick." : "";
    }

    // The new cover arrives by sync, which reads the station again.
    // True once the server has done it; a refusal is said in ImageError.
    private async Task<bool> ChangeImage(Func<Task<Station?>> change)
    {
        (ImageError, ImageIdle) = (null, false);
        try
        {
            await change();
            await ReloadAsync();
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ImageError = Access.Say(e);
            return false;
        }
        finally
        {
            ImageIdle = true;
        }
    }
}
