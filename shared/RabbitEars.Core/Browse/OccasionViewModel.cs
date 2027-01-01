using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>The three colors and the numbers a page draws behind an occasion, as OccasionWash says; each value in percent.</summary>
public sealed record OccasionLook(IReadOnlyList<string> Colors, int Strength, int Brightness, int Sharpness, int Reach);

/// <summary>
/// An occasion in season on the local calendar day and the movies and shows in it the profile
/// browses, by title, a page at a time, read from the replica. A library or household change reads
/// it again.
/// </summary>
public sealed partial class OccasionViewModel : PagedViewModel
{
    private readonly SignedIn signedIn;
    private readonly Guid occasionId;

    public OccasionViewModel(SignedIn signedIn, OccasionRoute route)
    {
        this.signedIn = signedIn;
        occasionId = route.OccasionId;
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Library);
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Household);
    }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    /// <summary>Null unless the occasion has three colors.</summary>
    [ObservableProperty]
    public partial OccasionLook? Look { get; private set; }

    public string EmptyText => "Nothing in this occasion yet.";

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        var today = DateOnly.FromDateTime(signedIn.Time.GetLocalNow().DateTime);
        var occasion = await signedIn.Sync.Replica.ReadAsync(db => DetailRows.ActiveOccasions(db, profile, today).FirstOrDefault(o => o.Id == occasionId));
        // One out of season, or holding nothing the profile browses, is not found, as the server answers it.
        if (occasion is null) throw new ApiFailure(404, "not_found", "This occasion isn’t in season.");
        Name = occasion.Name ?? "";
        Look = occasion.Colors is { Count: 3 } colors && colors.All(c => c.Length > 0) && occasion.Wash is { } w
            ? new OccasionLook(colors, w.Strength ?? 100, w.Brightness ?? 0, w.Sharpness ?? 0, w.Reach ?? 100)
            : null;
        await base.LoadAsync(cancel);
    }

    protected override async Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        var (items, marks) = await signedIn.Sync.Replica.ReadAsync(db =>
        {
            // One more than a page, to learn whether another follows.
            var page = CatalogRows.OccasionMembers(db, profile, occasionId, PageSize + 1, offset);
            return (page, ReplicaMarks.Read(db, profile, page));
        });
        var next = items.Count > PageSize ? offset + PageSize : (int?)null;
        return (items.Take(PageSize).Select(i => Cards.Item(i, marks)).OfType<Card>().ToList(), next);
    }
}
