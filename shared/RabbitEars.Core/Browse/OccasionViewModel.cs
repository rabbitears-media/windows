using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Browse;

/// <summary>The three colors and the numbers a page draws behind an occasion, as OccasionWash says; each value in percent.</summary>
public sealed record OccasionLook(IReadOnlyList<string> Colors, int Strength, int Brightness, int Sharpness, int Reach);

/// <summary>An occasion in season and the movies and shows in it, a page at a time.</summary>
public sealed partial class OccasionViewModel : PagedViewModel
{
    private readonly SignedIn signedIn;
    private readonly WatchReader reader;
    private readonly Guid occasionId;

    public OccasionViewModel(SignedIn signedIn, OccasionRoute route)
    {
        this.signedIn = signedIn;
        reader = new WatchReader(signedIn);
        occasionId = route.OccasionId;
        FollowLive(signedIn.Live, EventKind.Library, _ => true);
        Follow(signedIn.Live.On(EventKind.Watch_state, _ => Changed()));
    }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    /// <summary>Null unless the occasion has exactly three colors and a wash.</summary>
    [ObservableProperty]
    public partial OccasionLook? Look { get; private set; }

    public string EmptyText => "Nothing here yet.";

    protected override void Reloading() => reader.Reset();

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var occasion = await signedIn.Api.Occasions[occasionId].GetAsync(cancellationToken: cancel) ?? throw new InvalidOperationException("The server sent no occasion.");
        // One out of season is not found, as the server answers an adult who is not an admin.
        if (occasion.Active != true) throw new ApiFailure(404, "not_found", "This occasion isn’t in season.");
        Name = occasion.Name ?? "";
        Look = occasion.Colors is { Count: 3 } colors && occasion.Wash is { } w
            ? new OccasionLook(colors, w.Strength ?? 100, w.Brightness ?? 0, w.Sharpness ?? 0, w.Reach ?? 100)
            : null;
        await base.LoadAsync(cancel);
    }

    protected override async Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel)
    {
        var page = await signedIn.Api.Items.GetAsync(q =>
        {
            q.QueryParameters.OccasionId = occasionId;
            q.QueryParameters.Limit = PageSize;
            q.QueryParameters.Offset = offset;
        }, cancel);
        var items = (page?.Items ?? []).Where(i => i.Id is not null).ToList();
        var marks = await reader.ReadAsync(items, cancel);
        return (items.Select(i => Cards.Item(i, marks)).OfType<Card>().ToList(), page?.NextOffset);
    }
}
