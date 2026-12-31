using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;

namespace RabbitEars.Core.Music;

/// <summary>One order a list offers, as its Sort menu names it. Value is the listing's sort parameter; Ascending is its own direction.</summary>
public sealed record SortOption(string Title, Enum Value, bool Ascending);

/// <summary>One value of a Genre or Channel pick; a null Id is the "Any genre" entry.</summary>
public sealed record ListChoice(Guid? Id, string Name);

/// <summary>
/// A list's sort and its direction. Choosing the current sort again reverses it, on a server that
/// takes an order (list-order); another sort starts in its own direction. A list with a name keeps
/// its choice per profile on this device.
/// </summary>
public sealed partial class ListSort : ObservableObject
{
    private readonly ProfileValues values;
    private readonly string? key;

    public ListSort(SignedIn signedIn, string? list, IReadOnlyList<SortOption> options)
    {
        values = new ProfileValues(signedIn);
        Options = options;
        CanReverse = signedIn.Features.Has(ServerFeatures.ListOrder);
        key = list is null ? null : $"sort.{list}";
        var stored = key is null ? null : options.FirstOrDefault(o => o.Value.ToString() == values.Get(key));
        Chosen = stored ?? options[0];
        Reversed = stored is not null && CanReverse && values.Get(key + ".reversed") == "true";
    }

    public IReadOnlyList<SortOption> Options { get; }

    public bool CanReverse { get; }

    [ObservableProperty]
    public partial SortOption Chosen { get; private set; }

    [ObservableProperty]
    public partial bool Reversed { get; private set; }

    /// <summary>Raised once a choice changes the order.</summary>
    public event Action? Changed;

    [RelayCommand]
    public void Choose(SortOption option)
    {
        var reversed = option == Chosen && CanReverse && !Reversed;
        if (option == Chosen && reversed == Reversed) return;
        (Chosen, Reversed) = (option, reversed);
        if (key is not null)
        {
            values.Set(key, option.Value.ToString());
            values.Set(key + ".reversed", reversed ? "true" : null);
        }
        Changed?.Invoke();
    }

    /// <summary>The order parameter to send: null keeps the sort's own direction.</summary>
    internal T? Order<T>(T ascending, T descending) where T : struct =>
        Reversed ? (Chosen.Ascending ? descending : ascending) : null;

    /// <summary>The choice as a listing's identity, which a new choice changes.</summary>
    internal string Identity => $"{Chosen.Value}/{Reversed}";
}

/// <summary>
/// A list's filters, which combine: Unwatched, Favorites and one pick (a genre or a channel). Each
/// list offers only those its listing takes; they last while the screen does.
/// </summary>
public sealed partial class ListFilters : ObservableObject
{
    private readonly string pickTitle;

    /// <param name="pick">The pick's title, "Genre" or "Channel"; null offers none.</param>
    public ListFilters(bool offersUnwatched, bool offersFavorites, string? pick)
    {
        OffersUnwatched = offersUnwatched;
        OffersFavorites = offersFavorites;
        pickTitle = pick ?? "";
        OffersPick = pick is not null;
        Picked = Any;
        Choices = [Any];
    }

    public bool OffersUnwatched { get; }

    public bool OffersFavorites { get; }

    public bool OffersPick { get; }

    private ListChoice Any => new(null, $"Any {pickTitle.ToLowerInvariant()}");

    [ObservableProperty]
    public partial bool Unwatched { get; set; }

    [ObservableProperty]
    public partial bool Favorites { get; set; }

    /// <summary>The pick's values, its "Any" entry first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ListChoice> Choices { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PickLabel))]
    public partial ListChoice Picked { get; set; }

    /// <summary>"Genre", or "Genre: Jazz" once one is picked.</summary>
    public string PickLabel => Picked.Id is null ? pickTitle : $"{pickTitle}: {Picked.Name}";

    public bool IsOn => Unwatched || Favorites || Picked.Id is not null;

    /// <summary>Raised once a filter changes what the list holds.</summary>
    public event Action? Changed;

    /// <summary>The choices a listing offers; a pick no longer among them reads as Any.</summary>
    internal void Offer(IEnumerable<ListChoice> choices)
    {
        Choices = [Any, .. choices];
        if (Picked.Id is not null && !Choices.Any(c => c.Id == Picked.Id)) Picked = Any;
    }

    internal string Identity => $"{Unwatched}/{Favorites}/{Picked.Id}";

    partial void OnUnwatchedChanged(bool value) => Changed?.Invoke();

    partial void OnFavoritesChanged(bool value) => Changed?.Invoke();

    partial void OnPickedChanged(ListChoice value) => Changed?.Invoke();
}
