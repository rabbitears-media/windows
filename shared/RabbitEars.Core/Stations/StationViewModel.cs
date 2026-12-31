using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Stations;

/// <summary>One program of today's schedule. Time is the device's local "4:00 PM"; Length "1h 54m".</summary>
public sealed record ProgramRow(string Key, string Time, string Title, string Length, bool IsOnNow, bool IsPast);

/// <summary>One title's artwork the owner may pick as the station's image.</summary>
public sealed record ArtChoice(Guid ItemId, ArtworkKind Kind, string Label, string? Artwork);

/// <summary>
/// A station: what is on, today's schedule, tuning in, and for its owner editing, rules and its
/// image. Call <see cref="Tick"/> every 30 s while shown so the on-now marks and "left" move.
/// </summary>
public sealed partial class StationViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private readonly Guid id;
    private Station? station;
    private List<StationProgram> programs = [];

    public StationViewModel(SignedIn signedIn, StationRoute route)
    {
        this.signedIn = signedIn;
        id = route.StationId;
        FollowLive(signedIn.Live, EventKind.Station, e => e.StationId is null || e.StationId == id);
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

    /// <summary>"Edit rules…" while rules choose what it plays, else "Use rules…".</summary>
    [ObservableProperty]
    public partial string RulesLabel { get; private set; } = "Use rules…";

    /// <summary>Why the last change of the image failed; null otherwise.</summary>
    [ObservableProperty]
    public partial string? ImageError { get; private set; }

    public ObservableCollection<ProgramRow> Programs { get; } = [];

    /// <summary>Titles of the station's playlist whose artwork may be its image; read by <see cref="LoadArtChoicesAsync"/>.</summary>
    public ObservableCollection<ArtChoice> ArtChoices { get; } = [];

    /// <summary>Asked first when the station does not use rules yet, as they replace its titles.</summary>
    public const string UseRulesQuestion = "Use rules for this station?";

    public const string UseRulesWarning = "Replaces this station’s titles with those the rules match.";

    /// <summary>True when asking <see cref="UseRulesQuestion"/> must come before opening the rules.</summary>
    public bool RulesNeedConfirmation => station?.Smart != true;

    [RelayCommand]
    private void TuneIn() => signedIn.Navigator.Go(new StationPlayerRoute(id));

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Edit() => signedIn.Navigator.Go(new StationEditRoute(id));

    /// <summary>The dialog for the station's rules; null until the station is read, or for anyone but its owner.</summary>
    public SmartRulesViewModel? CreateRulesEditor() =>
        station is { PlaylistId: not null, Kind: not null } && CanEdit ? new SmartRulesViewModel(signedIn, SmartRulesTarget.ForStation(station)) : null;

    /// <summary>Recomputes what depends on the clock: the on-now marks and the "left". No network.</summary>
    public void Tick() => Render();

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var read = await signedIn.Api.Stations[id].GetAsync(cancellationToken: cancel)
            ?? throw new InvalidOperationException("The server sent no station.");
        var today = await Access.AllAsync(async offset =>
        {
            var page = await signedIn.Api.Stations[id].Schedule.GetAsync(
                q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        station = read;
        programs = [.. today.Where(p => p.StartsAt is not null && p.EndsAt is not null).OrderBy(p => p.StartsAt)];
        Render();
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

    /// <summary>Sets the station's image to the one a link names, which the server fetches once.</summary>
    public Task SetImageFromLinkAsync(string link, CancellationToken cancel = default) =>
        ChangeImage(() => signedIn.Api.Stations[id].Image.PutAsync(new CustomImageInput { Url = link.Trim() }, cancellationToken: cancel));

    /// <summary>Sets the station's image to a title's artwork, as <see cref="ArtChoices"/> lists.</summary>
    public Task SetImageFromChoiceAsync(ArtChoice choice, CancellationToken cancel = default) =>
        ChangeImage(() => signedIn.Api.Stations[id].Image.PutAsync(new CustomImageInput { ItemId = choice.ItemId, Kind = choice.Kind }, cancellationToken: cancel));

    /// <summary>Sets the station's image to a file's bytes; the server takes a JPEG, PNG, GIF or WebP image.</summary>
    public Task SetImageFromFileAsync(byte[] bytes, string contentType, CancellationToken cancel = default) =>
        ChangeImage(async () =>
        {
            await signedIn.Server.PutBytesAsync($"/api/v2/stations/{id}/image", bytes, contentType, cancel);
            return null;
        });

    [RelayCommand]
    private Task RemoveImageAsync() => ChangeImage(async () =>
    {
        await signedIn.Api.Stations[id].Image.DeleteAsync();
        return null;
    });

    /// <summary>Reads the station's playlist's titles whose artwork may be picked: a poster each, and a backdrop for movies and TV.</summary>
    public async Task LoadArtChoicesAsync(CancellationToken cancel = default)
    {
        if (station?.PlaylistId is not { } playlist) return;
        var entries = await Access.AllAsync(async offset =>
        {
            var page = await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[playlist].Entries.GetAsync(
                q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        var seen = new HashSet<Guid>();
        var choices = entries.Where(e => e.ItemId is { } item && seen.Add(item)).SelectMany(e =>
        {
            var name = PlaylistText.EntryTitle(e);
            var poster = e.Item?.PosterUrl ?? e.Album?.PosterUrl ?? e.Song?.PosterUrl ?? e.Artist?.PosterUrl;
            var choice = new List<ArtChoice> { new(e.ItemId!.Value, ArtworkKind.Poster, $"{name}, poster", poster) };
            if (e.Item is { } item) choice.Add(new(e.ItemId.Value, ArtworkKind.Backdrop, $"{name}, backdrop", item.BackdropUrl));
            return choice;
        }).ToList();
        ArtChoices.Patch(choices, c => (c.ItemId, c.Kind));
    }

    // The change is the owner's own: its echo would only reload what the answer already shows.
    private async Task ChangeImage(Func<Task<Station?>> change)
    {
        ImageError = null;
        signedIn.Live.Hold(EventKind.Station, id);
        try
        {
            await change();
            await ReloadAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ImageError = Describe(e);
        }
    }
}
