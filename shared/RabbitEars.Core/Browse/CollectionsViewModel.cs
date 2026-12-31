using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Browse;

/// <summary>The movie collections the profile may see, by name, a page at a time.</summary>
public sealed class CollectionsViewModel : PagedViewModel
{
    private readonly SignedIn signedIn;

    public CollectionsViewModel(SignedIn signedIn, CollectionsRoute _)
    {
        this.signedIn = signedIn;
        FollowLive(signedIn.Live, EventKind.Library, _ => true);
        Follow(signedIn.Live.On(EventKind.Watch_state, _ => Changed()));
    }

    public string Title => "Collections";

    public string EmptyText => "No collections.";

    protected override async Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel)
    {
        var page = await signedIn.Api.Collections.GetAsync(q =>
        {
            q.QueryParameters.Limit = PageSize;
            q.QueryParameters.Offset = offset;
        }, cancel);
        return ((page?.Items ?? []).Select(Cards.Collection).OfType<Card>().ToList(), page?.NextOffset);
    }
}
