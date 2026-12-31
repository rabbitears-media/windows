using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Browse;

/// <summary>A person and the movies and shows crediting them, a page at a time in <see cref="PagedViewModel.Items"/>.</summary>
public sealed partial class PersonViewModel : PagedViewModel
{
    private readonly SignedIn signedIn;
    private readonly WatchReader reader;
    private readonly Guid personId;

    public PersonViewModel(SignedIn signedIn, PersonRoute route)
    {
        this.signedIn = signedIn;
        reader = new WatchReader(signedIn);
        personId = route.PersonId;
        FollowLive(signedIn.Live, EventKind.Library, _ => true);
        Follow(signedIn.Live.On(EventKind.Watch_state, _ => Changed()));
    }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    public partial string? Headshot { get; private set; }

    public string FilmographyTitle => "Filmography";

    public string EmptyText => "Nothing in your libraries.";

    protected override void Reloading() => reader.Reset();

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var person = await signedIn.Api.People[personId].GetAsync(cancellationToken: cancel) ?? throw new InvalidOperationException("The server sent no person.");
        Name = person.Name ?? "";
        Headshot = person.HeadshotUrl;
        await base.LoadAsync(cancel);
    }

    protected override async Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel)
    {
        var page = await signedIn.Api.Items.GetAsync(q =>
        {
            q.QueryParameters.PersonId = personId;
            q.QueryParameters.Limit = PageSize;
            q.QueryParameters.Offset = offset;
        }, cancel);
        var items = (page?.Items ?? []).Where(i => i.Id is not null).ToList();
        var marks = await reader.ReadAsync(items, cancel);
        return (items.Select(i => Cards.Item(i, marks)).OfType<Card>().ToList(), page?.NextOffset);
    }
}
