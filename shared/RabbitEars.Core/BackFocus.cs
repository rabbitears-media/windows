using System.Runtime.CompilerServices;

namespace RabbitEars.Core;

/// <summary>
/// Where focus was on a screen left for another. List is the place among the screen's lists of the
/// one whose item, Key at Index, had focus; null when a control outside every list had it, Index
/// being its place among those controls, or -1 while focus was off the screen. Offsets are the
/// screen's scroll offsets, in its order.
/// </summary>
public sealed record FocusPlace(int? List, object? Key, int Index, IReadOnlyList<(double X, double Y)> Offsets);

/// <summary>
/// Puts focus and scroll back, as the TV clients do, when Back returns to a screen: each screen
/// left for another remembers its place, which Back takes once.
/// </summary>
public sealed class BackFocus
{
    private readonly ConditionalWeakTable<ScreenViewModel, FocusPlace> places = [];

    public void Remember(ScreenViewModel screen, FocusPlace place) => places.AddOrUpdate(screen, place);

    public FocusPlace? Take(ScreenViewModel screen) => places.TryGetValue(screen, out var place) && places.Remove(screen) ? place : null;

    /// <summary>What identifies an item across a reload: a card's key, as its progress may have changed; any other item's value.</summary>
    public static object? KeyOf(object? item) => item is Card card ? card.Key : item;

    /// <summary>The remembered item's index, wherever it moved; else the place it held, or the last of a shorter list; null for an empty one.</summary>
    public static int? IndexIn(IReadOnlyList<object?> items, FocusPlace place)
    {
        if (items.Count == 0) return null;
        for (var i = 0; i < items.Count; i++)
            if (Equals(KeyOf(items[i]), place.Key)) return i;
        return Math.Min(place.Index, items.Count - 1);
    }
}
