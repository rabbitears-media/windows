using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;

namespace RabbitEars.Core.Music;

/// <summary>One order a list offers, as its Sort menu names it. Value is the listing's sort; each sort starts in its own direction.</summary>
public sealed record SortOption(string Title, Enum Value);

/// <summary>One value of a Genre or Channel pick; a null Id is the "Any genre" entry.</summary>
public sealed record ListChoice(Guid? Id, string Name)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Name;
}

/// <summary>
/// A list's sort and its direction. Choosing the current sort again reverses it, as does the
/// Reverse Order toggle; another sort starts in its own direction. A list with a name keeps its
/// choice per profile on this device.
/// </summary>
public sealed partial class ListSort : ObservableObject
{
    private readonly ProfileValues values;
    private readonly string? key;

    public ListSort(SignedIn signedIn, string? list, IReadOnlyList<SortOption> options)
    {
        values = new ProfileValues(signedIn);
        Options = options.ToList();
        key = list is null ? null : $"sort.{list}";
        var stored = key is null ? null : options.FirstOrDefault(o => o.Value.ToString() == values.Get(key));
        Chosen = stored ?? options[0];
        Reversed = stored is not null && values.Get(key + ".reversed") == "true";
    }

    public IReadOnlyList<SortOption> Options { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial SortOption Chosen { get; private set; }

    /// <summary>"Sort: Title", the Sort menu's button.</summary>
    public string Label => $"Sort: {Chosen.Title}";

    [ObservableProperty]
    public partial bool Reversed { get; private set; }

    /// <summary>Raised once a choice changes the order.</summary>
    public event Action? Changed;

    [RelayCommand]
    public void Choose(SortOption option) => Set(option, option == Chosen && !Reversed);

    [RelayCommand]
    public void SetReversed(bool reversed) => Set(Chosen, reversed);

    private void Set(SortOption option, bool reversed)
    {
        if (option == Chosen && reversed == Reversed) return;
        (Chosen, Reversed) = (option, reversed);
        if (key is not null)
        {
            values.Set(key, option.Value.ToString());
            values.Set(key + ".reversed", reversed ? "true" : null);
        }
        Changed?.Invoke();
    }

    /// <summary>The choice as a listing's identity, which a new choice changes.</summary>
    internal string Identity => $"{Chosen.Value}/{Reversed}";
}

/// <summary>
/// A list's filters, which combine: Unwatched, Favorites, one pick (a genre or a channel) and
/// Downloaded. Each list offers only those its listing takes; they last for the profile until the
/// app quits, but Downloaded is one switch for every list, which going offline turns on.
/// </summary>
public sealed partial class ListFilters : ObservableObject
{
    private static readonly ConditionalWeakTable<SignedIn, Dictionary<string, Kept>> Lists = [];

    private readonly string pickTitle;
    private readonly Dictionary<string, Kept> held;
    private readonly string key;
    private readonly DownloadStore? downloads;
    private Guid? wanted;
    private bool quiet = true;

    private sealed record Kept(bool Unwatched, bool Favorites, Guid? Pick);

    /// <param name="list">The list's name, which its filters are kept under.</param>
    /// <param name="pick">The pick's title, "Genre" or "Channel"; null offers none.</param>
    /// <param name="offersDownloaded">Whether Downloaded is offered, where the device downloads.</param>
    public ListFilters(SignedIn signedIn, string list, bool offersUnwatched, bool offersFavorites, string? pick, bool offersDownloaded = false)
    {
        downloads = offersDownloaded ? signedIn.Downloads : null;
        OffersUnwatched = offersUnwatched;
        OffersFavorites = offersFavorites;
        pickTitle = pick ?? "";
        OffersPick = pick is not null;
        Picked = Any;
        Choices = new List<ListChoice> { Any };
        held = Lists.GetOrCreateValue(signedIn);
        key = $"{signedIn.ProfileId}/{list}";
        if (held.GetValueOrDefault(key) is { } kept) (Unwatched, Favorites, wanted) = (kept.Unwatched, kept.Favorites, kept.Pick);
        quiet = false;
    }

    public bool OffersUnwatched { get; }

    public bool OffersFavorites { get; }

    public bool OffersPick { get; }

    public bool OffersDownloaded => downloads is not null;

    /// <summary>Only what plays from this device.</summary>
    public bool Downloaded
    {
        get => downloads?.DownloadedOnly == true;
        set
        {
            if (downloads is not null && value != Downloaded) downloads.DownloadedOnly = value;
        }
    }

    /// <summary>What Downloaded keeps while it is on; null while it is off.</summary>
    internal IReadOnlySet<Guid>? Only => downloads?.Kept();

    /// <summary>"Nothing downloaded here yet." for an empty list while Downloaded is on.</summary>
    public string? DownloadedEmpty => Downloaded ? "Nothing downloaded here yet." : null;

    private ListChoice Any => new(null, $"Any {pickTitle.ToLowerInvariant()}");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOn), nameof(Count), nameof(Label))]
    public partial bool Unwatched { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOn), nameof(Count), nameof(Label))]
    public partial bool Favorites { get; set; }

    /// <summary>The pick's values, its "Any" entry first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ListChoice> Choices { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PickLabel), nameof(IsOn), nameof(Count), nameof(Label))]
    public partial ListChoice Picked { get; set; }

    /// <summary>"Genre", or "Genre: Jazz" once one is picked.</summary>
    public string PickLabel => Picked.Id is null ? pickTitle : $"{pickTitle}: {Picked.Name}";

    public bool IsOn => Count > 0;

    /// <summary>How many filters are on, as the Filter button's badge counts them.</summary>
    public int Count => (Unwatched ? 1 : 0) + (Favorites ? 1 : 0) + (Picked.Id is null ? 0 : 1) + (Downloaded ? 1 : 0);

    /// <summary>"Filter", or "Filter (2)" while some are on.</summary>
    public string Label => Count == 0 ? "Filter" : $"Filter ({Count})";

    /// <summary>Raised once a filter changes what the list holds.</summary>
    public event Action? Changed;

    /// <summary>Turns every filter off.</summary>
    [RelayCommand]
    public void Clear()
    {
        quiet = true;
        (Unwatched, Favorites, Picked, wanted) = (false, false, Any, null);
        Downloaded = false;
        quiet = false;
        Moved();
    }

    /// <summary>The list heard Downloaded switch, here or in another list, or what it keeps move.</summary>
    internal void DownloadsMoved()
    {
        OnPropertyChanged(nameof(Downloaded));
        OnPropertyChanged(nameof(DownloadedEmpty));
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(Label));
    }

    /// <summary>The choices a listing offers; a pick no longer among them reads as Any, and one kept from before is picked again.</summary>
    internal void Offer(IEnumerable<ListChoice> choices)
    {
        Choices = choices.Prepend(Any).ToList();
        var pick = Picked.Id ?? wanted;
        wanted = null;
        quiet = true;
        Picked = Choices.FirstOrDefault(c => c.Id == pick) ?? Any;
        quiet = false;
    }

    internal string Identity => $"{Unwatched}/{Favorites}/{Picked.Id}/{Downloaded}";

    partial void OnUnwatchedChanged(bool value) => Moved();

    partial void OnFavoritesChanged(bool value) => Moved();

    partial void OnPickedChanged(ListChoice value) => Moved();

    private void Moved()
    {
        if (quiet) return;
        held[key] = new(Unwatched, Favorites, Picked.Id ?? wanted);
        Changed?.Invoke();
    }
}
