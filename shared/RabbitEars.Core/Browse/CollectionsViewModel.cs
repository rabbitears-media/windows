using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>
/// The movie collections the profile browses, by name, read whole from the replica. A library or
/// household change reads them again; a watch change, which moves their counts and marks, at most
/// once a minute.
/// </summary>
public sealed class CollectionsViewModel : PagedViewModel
{
    private readonly SignedIn signedIn;
    private readonly WatchPacer pacer;

    public CollectionsViewModel(SignedIn signedIn, CollectionsRoute route)
    {
        this.signedIn = signedIn;
        pacer = new WatchPacer(signedIn.Time, Changed);
        var replica = signedIn.Sync.Replica;
        FollowReplica(replica, ReplicaGroup.Library);
        FollowReplica(replica, ReplicaGroup.Household);
        Follow(replica.OnChange(c =>
        {
            if (c.Group == ReplicaGroup.Watched) _ = pacer.HeardAsync();
        }));
    }

    public string Title => "Collections";

    public string EmptyText => "No collections yet.";

    protected override async Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        var collections = await signedIn.Sync.Replica.ReadAsync(db => CatalogRows.Collections(db, profile));
        cancel.ThrowIfCancellationRequested();
        pacer.Read();
        return (collections.Select(Cards.Collection).OfType<Card>().ToList(), null);
    }
}
