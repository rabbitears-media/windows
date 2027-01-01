using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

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
        Name = name;
        Title = $"Share “{name}”";
    }

    /// <summary>The playlist's name, shown under the dialog's "Share".</summary>
    public string Name { get; }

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
            if (row.IsHousehold) await SetHouseholdAsync(row.Id, old, access);
            else await SetProfileAsync(row.Id, old, access);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ChangeError = Access.Say(e);
        }
        Render();
    }

    private async Task SetProfileAsync(Guid profile, PlaylistShareAccess? old, PlaylistShareAccess? access)
    {
        await signedIn.Sync.Queue.SharePlaylistAsync(signedIn.ProfileId, playlistId, profile, old, access);
        shares.RemoveAll(s => s.ProfileId == profile);
        if (access is not null && Of(profile) is { } who)
            shares.Add(new PlaylistShare { ProfileId = profile, Name = who.Name, Kind = who.Kind, Color = who.Color, AvatarUrl = who.AvatarUrl, HouseholdId = who.HouseholdId, Access = access });
    }

    private async Task SetHouseholdAsync(Guid household, PlaylistShareAccess? old, PlaylistShareAccess? access)
    {
        await signedIn.Sync.Queue.ShareHouseholdAsync(signedIn.ProfileId, playlistId, household, old, access);
        householdShares.RemoveAll(s => s.HouseholdId == household);
        if (access is not null) householdShares.Add(new PlaylistHouseholdShare { HouseholdId = household, Name = households.FirstOrDefault(h => h.Id == household)?.Name, Access = access });
    }

    // A profile already shared with that is no longer a candidate keeps its share's own details.
    private ShareCandidate? Of(Guid profile) => candidates.FirstOrDefault(c => c.ProfileId == profile);

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        // The shares show even when the server cannot say who else the playlist can go to; why shows beside them.
        ChangeError = null;
        var profile = signedIn.ProfileId;
        (shares, householdShares) = await signedIn.Sync.Replica.ReadAsync(db => (ReadShares(db, profile), ReadHouseholdShares(db)));
        Render();
        var api = signedIn.Api.Profiles[profile];
        try
        {
            var list = await api.ShareHouseholds.GetAsync(cancellationToken: cancel);
            var people = await Access.AllAsync(async offset =>
            {
                var page = await api.ShareCandidates.GetAsync(q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; }, cancel);
                return (page?.Items, page?.NextOffset);
            });
            (households, candidates) = (list?.Items ?? [], people);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ChangeError = Access.Say(e);
        }
        Render();
    }

    private List<PlaylistHouseholdShare> ReadHouseholdShares(SqliteConnection db) =>
        db.Rows("""
            SELECT s.household_id, h.name, s.access, s.created_at FROM playlist_household_share s
                JOIN household h ON h.id = s.household_id
            WHERE s.playlist_id = ?1 ORDER BY h.name COLLATE NOCASE, h.id
            """, r => ReplicaRows.Known<PlaylistShareAccess>(ReplicaRows.Text(r, "access")) is { } access
            ? new PlaylistHouseholdShare
            {
                PlaylistId = playlistId,
                HouseholdId = ReplicaRows.Id(r, "household_id"),
                Name = r.GetString(r.GetOrdinal("name")),
                Access = access,
                CreatedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "created_at")),
            }
            : null, playlistId).OfType<PlaylistHouseholdShare>().ToList();

    /// <summary>Each profile's household is the server's label: one it shares with the owner, the owner's own first, else its own.</summary>
    private List<PlaylistShare> ReadShares(SqliteConnection db, Guid profile) =>
        db.Rows("""
            SELECT s.account_id, c.name, c.kind, c.color, s.access, s.created_at,
                COALESCE((SELECT m.household_id FROM membership m
                    JOIN membership mine ON mine.household_id = m.household_id AND mine.account_id = ?1
                    JOIN household mh ON mh.id = m.household_id
                    WHERE m.account_id = c.id
                    ORDER BY m.household_id IS NOT (SELECT household_id FROM account WHERE id = ?1),
                        mh.created_at, m.household_id LIMIT 1), c.household_id) AS household_id
            FROM playlist_share s JOIN account_card c ON c.id = s.account_id
            WHERE s.playlist_id = ?2 ORDER BY c.name COLLATE NOCASE, c.id
            """, r => ReplicaRows.Known<PlaylistShareAccess>(ReplicaRows.Text(r, "access")) is { } access && ReplicaRows.Known<AccountKind>(ReplicaRows.Text(r, "kind")) is { } kind
            ? new PlaylistShare
            {
                PlaylistId = playlistId,
                ProfileId = ReplicaRows.Id(r, "account_id"),
                Name = r.GetString(r.GetOrdinal("name")),
                Kind = kind,
                Access = access,
                CreatedAt = ReplicaRows.Instant(ReplicaRows.Long(r, "created_at")),
                Color = ReplicaRows.Text(r, "color"),
                HouseholdId = ReplicaRows.Id(r, "household_id"),
            }
            : null, profile, playlistId).OfType<PlaylistShare>().ToList();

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
