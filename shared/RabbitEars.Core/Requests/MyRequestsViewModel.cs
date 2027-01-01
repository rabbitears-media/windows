using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Requests;

/// <summary>
/// One of the profile's own requests: its poster, status, caption, how many seasons are available,
/// and the reason of a declined or failed one. Route is where choosing it goes.
/// </summary>
public sealed record RequestRow(Guid Id, string Title, string? Artwork, string? Status, string StatusColor, string Caption, string? Seasons, string? Reason, Route Route)
{
    public string ReasonLabel => RequestsText.ReasonLabel;

    public string WithdrawText => RequestsText.WithdrawText;
}

/// <summary>
/// Requests' My requests: what the profile asked for, newest first, each with Withdraw, which
/// takes back the profile's own ask and removes its row at once. A title the library has and the
/// profile can open opens there.
/// </summary>
public sealed partial class MyRequestsViewModel : RequestsScreenViewModel
{
    private readonly HashSet<Guid> withdrawing = [];

    public MyRequestsViewModel(SignedIn signedIn) : base(signedIn)
    {
    }

    public ObservableCollection<RequestRow> Rows { get; } = [];

    /// <summary>"You have not requested anything yet." once the answer is in and lists none; else null.</summary>
    [ObservableProperty]
    public partial string? EmptyText { get; private set; }

    /// <summary>Why the last withdrawal failed.</summary>
    [ObservableProperty]
    public partial string? ActionError { get; private set; }

    [RelayCommand]
    public void OpenBrowse() => signedIn.Navigator.Go(new RequestsRoute());

    [RelayCommand]
    public void Open(RequestRow row) => signedIn.Navigator.Go(row.Route);

    /// <summary>Takes the request back; a second press of it while the first is under way does nothing.</summary>
    [RelayCommand]
    public async Task WithdrawAsync(RequestRow row)
    {
        if (!Online || !withdrawing.Add(row.Id)) return;
        ActionError = null;
        try
        {
            await signedIn.Api.Requests[row.Id].DeleteAsync(q => q.QueryParameters.Withdraw = true);
            Rows.Remove(row);
            EmptyText = Rows.Count == 0 ? RequestsText.NoneYet : null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (e is ApiFailure f && RequestsOff(f)) return;
            ActionError = Describe(e);
            Changed();
        }
        finally
        {
            withdrawing.Remove(row.Id);
        }
    }

    protected override async Task ReadAsync(CancellationToken cancel)
    {
        var list = await signedIn.Api.Requests.GetAsync(q => q.QueryParameters.Mine = true, cancel);
        var requests = (list?.Items ?? []).Where(r => r is { Id: not null, Kind: not null, TmdbId: not null, Title: not null }).ToList();
        var openable = await RequestCards.OpenableAsync(signedIn.Sync, signedIn.ProfileId, requests.Select(r => r.ItemId));
        Rows.Patch([.. requests.Select(r => Row(r, openable))], r => r.Id);
        EmptyText = Rows.Count == 0 ? RequestsText.NoneYet : null;
    }

    // An available request with a library item opens there; every other opens its page in Requests.
    private static RequestRow Row(MediaRequest r, HashSet<Guid> openable)
    {
        var seasons = r.Seasons ?? [];
        return new RequestRow(r.Id!.Value, r.Title!, r.PosterUrl, RequestsText.StatusLabel(r.Status), RequestsText.StatusColor(r.Status),
            RequestsText.Caption(r.Kind, r.ReleaseDate),
            seasons.Count > 0 ? RequestsText.SeasonsAvailable(seasons.Count(s => s.Available == true), seasons.Count) : null,
            string.IsNullOrEmpty(r.Reason) ? null : r.Reason,
            RequestCards.RouteOf(r.Kind!.Value, r.TmdbId!.Value, r.Status == MediaRequestStatus.Available ? r.ItemId : null, openable));
    }
}
