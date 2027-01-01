using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Requests;

/// <summary>
/// A TMDB title's page in Requests: what it is, its state, and Request. A movie has one Request,
/// and a checklist of its collection's movies when it has one, each sent as a request of its own, in
/// turn, each success shown at once and the first refusal said after the rest are tried. A show
/// has a checklist of its seasons, those in the library or already asked for locked with their
/// status, and one Request for the picked ones; a declined request closes it. The lead is the
/// library's page for a title the profile can open there, else the state. A Request cannot be sent
/// twice by a double press, and a conflict reads the page again.
/// </summary>
public sealed partial class RequestTitleViewModel : RequestsScreenViewModel
{
    private readonly RequestTitleRoute route;
    private DiscoverDetails? details;
    private string? reason;
    private HashSet<Guid> openable = [];
    private bool sending;

    public RequestTitleViewModel(SignedIn signedIn, RequestTitleRoute route) : base(signedIn)
    {
        this.route = route;
        IsMovie = route.Kind == TitleKind.Movie;
        Parts = new PickList("movie", RequestsText.NothingSelected);
        Seasons = new PickList("season", RequestsText.NothingNew);
        Parts.Changed += Refresh;
        Seasons.Changed += Refresh;
    }

    public bool IsMovie { get; }

    public bool IsShow => !IsMovie;

    /// <summary>The collection's movies, for a movie in one.</summary>
    public PickList Parts { get; }

    /// <summary>A show's seasons.</summary>
    public PickList Seasons { get; }

    /// <summary>"Title (2026)".</summary>
    [ObservableProperty]
    public partial string Heading { get; private set; } = "";

    /// <summary>The poster's server-relative address.</summary>
    [ObservableProperty]
    public partial string? Artwork { get; private set; }

    /// <summary>"2h 4m · Drama, Mystery · Released Nov 21, 2026".</summary>
    [ObservableProperty]
    public partial string Meta { get; private set; } = "";

    [ObservableProperty]
    public partial string? Overview { get; private set; }

    /// <summary>Why a declined or failed request was, when the server says.</summary>
    [ObservableProperty]
    public partial string? Reason { get; private set; }

    /// <summary>The lead's word when the title is in the library or a request holds it: "Available", "Requested"; null when Request is offered instead.</summary>
    [ObservableProperty]
    public partial string? StateLabel { get; private set; }

    [ObservableProperty]
    public partial string StateColor { get; private set; } = "";

    /// <summary>Where the lead goes: the library's page for a title it has and the profile can open; null otherwise.</summary>
    [ObservableProperty]
    public partial Route? LibraryRoute { get; private set; }

    /// <summary>The lead is a button to the library's page, reading Available.</summary>
    [ObservableProperty]
    public partial bool OpensLibrary { get; private set; }

    /// <summary>The lead is the state alone, as a chip.</summary>
    [ObservableProperty]
    public partial bool ShowsState { get; private set; }

    /// <summary>A movie the profile can ask for: Request leads.</summary>
    [ObservableProperty]
    public partial bool ShowsAsk { get; private set; }

    /// <summary>Why the last Request of this title, or of a show's seasons, was refused.</summary>
    [ObservableProperty]
    public partial string? RequestError { get; private set; }

    [ObservableProperty]
    public partial string? CollectionName { get; private set; }

    public bool ShowsParts => CollectionName is not null;

    /// <summary>Why the last Request of collection movies was refused.</summary>
    [ObservableProperty]
    public partial string? PartsError { get; private set; }

    /// <summary>A show's seasons can be picked and asked for: a declined request closes them.</summary>
    [ObservableProperty]
    public partial bool SeasonsOpen { get; private set; }

    [RelayCommand]
    public void OpenLibrary()
    {
        if (LibraryRoute is { } library) signedIn.Navigator.Go(library);
    }

    /// <summary>A movie's own Request.</summary>
    [RelayCommand(CanExecute = nameof(CanAsk))]
    public Task RequestAsync() => SendAsync(async () =>
    {
        RequestError = null;
        try
        {
            Record(await PostAsync(route.Kind, route.TmdbId, null));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Refused(e, error => RequestError = error);
        }
    });

    /// <summary>The picked movies of the collection, one request each in turn.</summary>
    [RelayCommand(CanExecute = nameof(CanAskParts))]
    public Task RequestPartsAsync() => SendAsync(async () =>
    {
        PartsError = null;
        Exception? failed = null;
        foreach (var key in Parts.PickedKeys)
        {
            try
            {
                Record(await PostAsync(TitleKind.Movie, key, null));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                failed ??= e;
            }
        }
        if (failed is null) Parts.Clear();
        else Refused(failed, error => PartsError = error);
    });

    /// <summary>The picked seasons of a show.</summary>
    [RelayCommand(CanExecute = nameof(CanAskSeasons))]
    public Task RequestSeasonsAsync() => SendAsync(async () =>
    {
        RequestError = null;
        try
        {
            Record(await PostAsync(route.Kind, route.TmdbId, [.. Seasons.PickedKeys.Select(k => (int?)k)]));
            Seasons.Clear();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Refused(e, error => RequestError = error);
        }
    });

    private bool CanAsk => Online && !sending;

    private bool CanAskParts => CanAsk && Parts.Picked > 0;

    private bool CanAskSeasons => CanAsk && Seasons.Picked > 0;

    protected override async Task ReadAsync(CancellationToken cancel)
    {
        var read = IsMovie
            ? await signedIn.Api.Discover.Movies[route.TmdbId].GetAsync(cancellationToken: cancel)
            : await signedIn.Api.Discover.Shows[route.TmdbId].GetAsync(cancellationToken: cancel);
        if (read is null) return;
        var why = read.Request is { Id: { } id, Status: MediaRequestStatus.Declined or MediaRequestStatus.Failed } ? await ReasonAsync(id, cancel) : null;
        var held = await RequestCards.OpenableAsync(signedIn.Sync, signedIn.ProfileId, [read.ItemId]);
        if (cancel.IsCancellationRequested) return;
        (details, reason, openable) = (read, why, held);
        Show();
    }

    // The request's own page holds the reason; a reader who may not see it goes without.
    private async Task<string?> ReasonAsync(Guid id, CancellationToken cancel)
    {
        try
        {
            return (await signedIn.Api.Requests[id].GetAsync(cancellationToken: cancel))?.Reason;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    private async Task SendAsync(Func<Task> send)
    {
        if (sending || !Online) return;
        sending = true;
        Refresh();
        try
        {
            await send();
        }
        finally
        {
            sending = false;
            Refresh();
        }
    }

    private async Task<MediaRequest> PostAsync(TitleKind kind, long tmdbId, List<int?>? seasons) =>
        await signedIn.Api.Requests.PostAsync(new MediaRequestInput { Kind = kind, TmdbId = tmdbId, Seasons = seasons })
        ?? throw new InvalidOperationException("The server answered no request.");

    // Says why a request was refused; a conflict means the title's state changed under the page.
    private void Refused(Exception e, Action<string> say)
    {
        if (e is ApiFailure f)
        {
            if (RequestsOff(f)) return;
            if (f.Status == 409) Changed();
        }
        say(e switch
        {
            ApiFailure { Code: "available" } => RequestsText.AlreadyAvailable,
            ApiFailure { Code: "request_declined" } => RequestsText.Declined,
            _ => Describe(e),
        });
    }

    // Puts a new request on the page: on the title, its seasons, and its row in the collection.
    private void Record(MediaRequest made)
    {
        if (details is not { } d) return;
        var held = new DiscoverTitleRequest { Id = made.Id, Status = made.Status, Mine = true };
        if (made.TmdbId == d.TmdbId)
        {
            d.Request = held;
            foreach (var season in d.Seasons ?? []) season.Requested = (made.Seasons ?? []).Any(s => s.Number == season.Number);
        }
        foreach (var part in d.Collection?.Parts ?? [])
            if (part.TmdbId == made.TmdbId) part.Request = held;
        Show();
    }

    private void Refresh()
    {
        RequestCommand.NotifyCanExecuteChanged();
        RequestPartsCommand.NotifyCanExecuteChanged();
        RequestSeasonsCommand.NotifyCanExecuteChanged();
    }

    private void Show()
    {
        if (details is not { } d) return;
        var status = d.Request?.Status;
        var closed = status == MediaRequestStatus.Declined;
        var seasons = d.Seasons ?? [];
        Heading = RequestsText.Headline(d.Title, d.ReleaseDate);
        Artwork = d.PosterUrl;
        Overview = d.Overview;
        Reason = string.IsNullOrEmpty(reason) ? null : reason;
        Meta = Words.Join(TimeText.Runtime(d.RuntimeMinutes), IsShow && seasons.Count > 0 ? Words.Count(seasons.Count, "season") : null, Words.List(d.Genres ?? []),
            IsMovie && RequestsText.Day(d.ReleaseDate) is { Length: > 0 } day ? $"Released {day}" : null);

        // The library's page leads, else the state of a request that holds a movie or ended a show's, else Request for a movie.
        var badge = status is { } s && (IsMovie ? s != MediaRequestStatus.Available : closed || s == MediaRequestStatus.Failed) ? status : null;
        var lead = RequestsText.StateOf(d.ItemId, badge);
        StateLabel = RequestsText.StatusLabel(lead);
        StateColor = RequestsText.StatusColor(lead);
        LibraryRoute = d.ItemId is { } item && openable.Contains(item) ? new ItemRoute(item) : null;
        OpensLibrary = LibraryRoute is not null;
        ShowsState = StateLabel is not null && LibraryRoute is null;
        ShowsAsk = IsMovie && lead is null;

        CollectionName = d.Collection?.Name is { Length: > 0 } name ? name : null;
        OnPropertyChanged(nameof(ShowsParts));
        Parts.Show([.. (d.Collection?.Parts ?? []).Where(p => p.TmdbId is not null).Select(p =>
        {
            var held = p.ItemId is not null || (p.Request is not null && p.Request.Status != MediaRequestStatus.Available);
            var state = p.ItemId is not null ? MediaRequestStatus.Available : held ? p.Request!.Status : null;
            return new PickData(p.TmdbId!.Value, p.Title ?? "", RequestsText.Year(p.ReleaseDate) is { Length: > 0 } year ? year : null,
                p.TmdbId == route.TmdbId ? RequestsText.ThisMovie : null, RequestsText.StatusLabel(state), RequestsText.StatusColor(state), held, held);
        })]);

        SeasonsOpen = IsShow && !closed;
        Seasons.Show([.. seasons.Where(x => x.Number is not null).Select(x =>
        {
            var held = x.Available == true || x.Requested == true;
            var state = x.Available == true ? MediaRequestStatus.Available : x.Requested == true ? status ?? MediaRequestStatus.Pending : (MediaRequestStatus?)null;
            return new PickData(x.Number!.Value, string.IsNullOrEmpty(x.Name) ? $"Season {x.Number}" : x.Name,
                Words.Join(x.Episodes is { } n ? Words.Count(n, "episode") : null, RequestsText.Year(x.AirDate)),
                null, RequestsText.StatusLabel(state), RequestsText.StatusColor(state), held, held || closed);
        })]);
        Refresh();
    }
}
