using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>
/// A person and every title the profile browses that credits them, by title, read once from the
/// replica: like the references, it follows no later change.
/// </summary>
public sealed partial class PersonViewModel : PagedViewModel
{
    private readonly SignedIn signedIn;
    private readonly Guid personId;

    public PersonViewModel(SignedIn signedIn, PersonRoute route)
    {
        this.signedIn = signedIn;
        personId = route.PersonId;
    }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    public partial string? Headshot { get; private set; }

    /// <summary>The name's first letter, which stands for a headshot that has not arrived; "" before the first read.</summary>
    public string Initial => Name.Length > 0 ? StringInfo.GetNextTextElement(Name).ToUpperInvariant() : "";

    /// <summary>The "#RRGGBB" the initial sits on, which the person's id picks.</summary>
    public string Color => SessionText.Color(null, personId);

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(Initial));

    /// <summary>"12 titles": how many the profile browses that credit them; empty before the first read.</summary>
    [ObservableProperty]
    public partial string CountText { get; private set; } = "";

    public string FilmographyTitle => "Filmography";

    public string EmptyText => "Nothing in your libraries.";

    protected override async Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        var (person, items, marks) = await signedIn.Sync.Replica.ReadAsync(db =>
        {
            var titles = CatalogRows.Credited(db, profile, personId);
            return (CatalogRows.Person(db, profile, personId), titles, ReplicaMarks.Read(db, profile, titles));
        });
        cancel.ThrowIfCancellationRequested();
        // One the profile does not meet is not found, as the server answers it.
        if (person is null) throw new ApiFailure(404, "not_found", "Not available.");
        Name = person.Name ?? "";
        Headshot = person.HeadshotUrl;
        CountText = Format.Words.Count(items.Count, "title");
        return (items.Select(i => Cards.Item(i, marks)).OfType<Card>().ToList(), null);
    }
}
