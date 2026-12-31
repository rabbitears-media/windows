using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Playlists;

/// <summary>
/// A household or a profile the owner may share the playlist with. Access is null while it is not
/// shared; Choices are what it may be given, Not shared first (a kid may only view). Color is its
/// "#RRGGBB" for the initial's circle, null when the server sent none.
/// </summary>
public sealed record ShareRow(Guid Id, string Title, string? Subtitle, string? AvatarUrl, string? Color, string Initial, bool IsHousehold,
    PlaylistShareAccess? Access, string AccessLabel, IReadOnlyList<Choice<PlaylistShareAccess?>> Choices);

/// <summary>
/// Whom a playlist is shared with: every household and profile the owner may share it with, each
/// with its access. Call <see cref="ScreenViewModel.AppearAsync"/> to load.
/// </summary>
public sealed partial class PlaylistSharesViewModel : ScreenViewModel
{
    private static readonly IReadOnlyList<Choice<PlaylistShareAccess?>> ViewOrEdit =
        [new(null, "Not shared"), new(PlaylistShareAccess.Read, "Can view"), new(PlaylistShareAccess.Write, "Can edit")];

    private static readonly IReadOnlyList<Choice<PlaylistShareAccess?>> ViewOnly = [new(null, "Not shared"), new(PlaylistShareAccess.Read, "Can view")];

    private readonly SignedIn signedIn;
    private readonly Guid playlistId;
    private List<ShareHousehold> households = [];
    private List<ShareCandidate> candidates = [];
    private List<PlaylistShare> shares = [];
    private List<PlaylistHouseholdShare> householdShares = [];

    public PlaylistSharesViewModel(SignedIn signedIn, Guid playlistId, string name)
    {
        this.signedIn = signedIn;
        this.playlistId = playlistId;
        Title = $"Share “{name}”";
    }

    /// <summary>Share “Name”.</summary>
    public string Title { get; }

    public ObservableCollection<ShareRow> Households { get; } = [];

    public ObservableCollection<ShareRow> People { get; } = [];

    /// <summary>Why the last change failed; null after one that succeeds.</summary>
    [ObservableProperty]
    public partial string? ChangeError { get; private set; }

    /// <summary>Gives the household or profile this access, or ends the share for null. Raises <see cref="ChangeError"/> on a refusal.</summary>
    public async Task SetAccessAsync(ShareRow row, PlaylistShareAccess? access, CancellationToken cancel = default)
    {
        ChangeError = null;
        var old = row.Access;
        if (old == access) return;
        try
        {
            if (row.IsHousehold) await SetHouseholdAsync(row.Id, old, access, cancel);
            else await SetProfileAsync(row.Id, old, access, cancel);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ChangeError = Describe(e);
        }
        Render();
    }

    private async Task SetProfileAsync(Guid profile, PlaylistShareAccess? old, PlaylistShareAccess? access, CancellationToken cancel)
    {
        var api = signedIn.Api.Profiles[signedIn.ProfileId].Playlists[playlistId].Shares;
        if (old is null) await api.PostAsync(new PlaylistShareInput { ProfileId = profile, Access = access }, cancellationToken: cancel);
        else if (access is null) await api[profile].DeleteAsync(cancellationToken: cancel);
        else await api[profile].PutAsync(new PlaylistShareChange { Access = access }, cancellationToken: cancel);
        shares.RemoveAll(s => s.ProfileId == profile);
        if (access is not null && Of(profile) is { } who)
            shares.Add(new PlaylistShare { ProfileId = profile, Name = who.Name, Kind = who.Kind, Color = who.Color, AvatarUrl = who.AvatarUrl, HouseholdId = who.HouseholdId, Access = access });
    }

    private async Task SetHouseholdAsync(Guid household, PlaylistShareAccess? old, PlaylistShareAccess? access, CancellationToken cancel)
    {
        var api = signedIn.Api.Profiles[signedIn.ProfileId].Playlists[playlistId].HouseholdShares;
        if (old is null) await api.PostAsync(new PlaylistHouseholdShareInput { HouseholdId = household, Access = access }, cancellationToken: cancel);
        else if (access is null) await api[household].DeleteAsync(cancellationToken: cancel);
        else await api[household].PutAsync(new PlaylistShareChange { Access = access }, cancellationToken: cancel);
        householdShares.RemoveAll(s => s.HouseholdId == household);
        if (access is not null) householdShares.Add(new PlaylistHouseholdShare { HouseholdId = household, Name = households.FirstOrDefault(h => h.Id == household)?.Name, Access = access });
    }

    // A profile already shared with that is no longer a candidate keeps its share's own details.
    private ShareCandidate? Of(Guid profile) => candidates.FirstOrDefault(c => c.ProfileId == profile);

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var api = signedIn.Api.Profiles[signedIn.ProfileId];
        var list = await api.ShareHouseholds.GetAsync(cancellationToken: cancel);
        var people = await Access.AllAsync(async offset =>
        {
            var page = await api.ShareCandidates.GetAsync(q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        var current = await Access.AllAsync(async offset =>
        {
            var page = await api.Playlists[playlistId].Shares.GetAsync(q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        var currentHouseholds = await Access.AllAsync(async offset =>
        {
            var page = await api.Playlists[playlistId].HouseholdShares.GetAsync(q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        (households, candidates, shares, householdShares) = (list?.Items ?? [], people, current, currentHouseholds);
        Render();
    }

    private void Render()
    {
        // Households are named on a profile only when the owner is in more than one.
        var named = households.Count > 1 ? households : [];
        string? HouseholdName(Guid? id) => named.FirstOrDefault(h => h.Id == id)?.Name;
        var rows = new List<ShareRow>();
        foreach (var c in candidates)
        {
            if (c.ProfileId is not { } id) continue;
            rows.Add(Person(id, c.Name, c.Kind, c.Color, c.AvatarUrl, HouseholdName(c.HouseholdId)));
        }
        foreach (var s in shares.Where(s => s.ProfileId is { } id && candidates.All(c => c.ProfileId != id)))
            rows.Add(Person(s.ProfileId!.Value, s.Name, s.Kind, s.Color, s.AvatarUrl, HouseholdName(s.HouseholdId)));
        People.Patch(rows, r => r.Id);
        Households.Patch([.. households.Where(h => h.Id is not null).Select(h =>
            Row(h.Id!.Value, h.Name ?? "", Words.Count(h.Profiles ?? 0, "profile"), null, null, true, householdShares.FirstOrDefault(s => s.HouseholdId == h.Id)?.Access, ViewOrEdit))], r => r.Id);
    }

    private ShareRow Person(Guid id, string? name, AccountKind? kind, string? color, string? avatar, string? household)
    {
        var subtitle = Words.Join(household, kind == AccountKind.Kid ? "Kid" : null);
        // Only an adult may be given edit; a kind this client does not know is offered view alone.
        return Row(id, name ?? "", subtitle.Length == 0 ? null : subtitle, avatar, string.IsNullOrEmpty(color) ? null : color, false,
            shares.FirstOrDefault(s => s.ProfileId == id)?.Access, kind == AccountKind.Adult ? ViewOrEdit : ViewOnly);
    }

    private static ShareRow Row(Guid id, string title, string? subtitle, string? avatar, string? color, bool household, PlaylistShareAccess? access,
        IReadOnlyList<Choice<PlaylistShareAccess?>> choices) =>
        new(id, title, subtitle, avatar, color, title.Length == 0 ? "?" : title.EnumerateRunes().First().ToString().ToUpperInvariant(), household, access,
            access switch { PlaylistShareAccess.Read => "Can view", PlaylistShareAccess.Write => "Can edit", _ => "Not shared" }, choices);
}
