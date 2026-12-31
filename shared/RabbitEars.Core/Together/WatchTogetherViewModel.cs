using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Together;

/// <summary>
/// An open Watch Together the profile finds. People: "You, Helga and Jason", each person once.
/// Status: "Waiting for everyone", "Watch Together · 3 here" in the lobby, "Playing", "Helga paused"
/// or "Paused". JoinLabel ("Join Helga") is null for the one this device is in.
/// </summary>
public sealed record TogetherRow(Guid Id, Guid ItemId, string Title, string People, string Status, bool IsMember, string? JoinLabel, Route Details);

/// <summary>
/// Every open Watch Together the profile finds, newest first: those it is in and those every one of
/// whose members it sees, on titles it may see. Join joins one on this device; the one this device
/// is in shows as Mine, with its lobby, Play Together and Leave, and opens the player once it plays.
/// A lobby is opened from a title's details. Reloads on every watch_together event.
/// </summary>
public sealed partial class WatchTogetherViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;

    public WatchTogetherViewModel(SignedIn signedIn, WatchTogetherRoute route)
    {
        _ = route;
        this.signedIn = signedIn;
        FollowLive(signedIn.Live, EventKind.Watch_together, _ => true);
    }

    public ObservableCollection<TogetherRow> Sessions { get; } = [];

    /// <summary>The one this device is in, by its title: the lobby, Play Together and Leave; null for none.</summary>
    [ObservableProperty]
    public partial TitleTogether? Mine { get; private set; }

    /// <summary>Nothing open to join or in: the page says "No one is watching together right now."</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    public static string EmptyText => "No one is watching together right now.";

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var me = signedIn.ProfileId;
        var all = await Access.AllAsync(async offset =>
        {
            var page = await signedIn.Api.WatchTogether.GetAsync(q => { q.QueryParameters.Limit = 50; q.QueryParameters.Offset = offset; }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        if (cancel.IsCancellationRequested) return;
        var open = all.Where(w => w.Status != WatchTogetherStatus.Ended && w.Id is not null && w.ItemId is not null && w.Kind is not null).ToList();
        Sessions.Patch([.. open.Select(w => Row(w, me))], r => r.Id);
        IsEmpty = Sessions.Count == 0;
        var mine = open.FirstOrDefault(w => TogetherText.IsMember(w, me));
        if (mine?.ItemId != Mine?.ItemId)
        {
            Mine?.Dispose();
            Mine = mine is null ? null : new TitleTogether(signedIn, mine.ItemId!.Value);
        }
        if (Mine is not null && IsShown) await Mine.AppearAsync();
    }

    private static TogetherRow Row(WatchTogether w, Guid me)
    {
        var member = TogetherText.IsMember(w, me);
        var people = TogetherText.People(w, me).Select(m => TogetherText.IsThisDevice(m, me) ? "You" : TogetherText.Name(m, me)).ToList();
        var status = w.Hold is not null ? TogetherText.WaitingTitle
            : w.Started != true ? TogetherText.LobbyHeading(w, me)
            : w.Playing == true ? "Playing"
            : TogetherText.Paused(w, me) ?? "Paused";
        Route details = w.Kind == WatchTogetherKind.Video ? new VideoRoute(w.ItemId!.Value) : new ItemRoute(w.ItemId!.Value);
        return new TogetherRow(w.Id!.Value, w.ItemId!.Value, w.Title ?? "", TogetherText.Names(people), status, member,
            member ? null : TogetherText.JoinLabel(w, me), details);
    }

    /// <summary>Joins on this device; the lobby then shows as Mine, or the player opens if it plays.</summary>
    [RelayCommand]
    private async Task JoinAsync(TogetherRow row)
    {
        if (row.IsMember) return;
        Mine?.Dispose();
        var mine = Mine = new TitleTogether(signedIn, row.ItemId);
        await mine.AppearAsync();
        await mine.JoinAsync(row.Id);
        Changed();
    }

    [RelayCommand]
    private void Open(TogetherRow row) => signedIn.Navigator.Go(row.Details);

    /// <summary>Hidden, this device leaves the lobby it is in, as leaving a title's details does; shown again, it reloads.</summary>
    public override void Disappear()
    {
        base.Disappear();
        Mine?.Disappear();
        Changed();
    }

    public override void Dispose()
    {
        Mine?.Dispose();
        base.Dispose();
    }
}
