using System.Collections.ObjectModel;

namespace RabbitEars.Core;

public static class Collections
{
    /// <summary>
    /// Makes target hold items, in order, touching only what differs, so a list on screen keeps its
    /// scroll position and focus through a reload. Items are matched by key; a matched item is
    /// replaced only when it no longer equals the new one.
    /// </summary>
    public static void Patch<T, TKey>(this ObservableCollection<T> target, IReadOnlyList<T> items, Func<T, TKey> key)
        where TKey : notnull
    {
        var wanted = items.Select(key).ToHashSet();
        for (var i = target.Count - 1; i >= 0; i--)
            if (!wanted.Contains(key(target[i]))) target.RemoveAt(i);
        for (var i = 0; i < items.Count; i++)
        {
            var k = key(items[i]);
            var at = -1;
            for (var j = i; j < target.Count; j++)
                if (EqualityComparer<TKey>.Default.Equals(key(target[j]), k)) { at = j; break; }
            if (at < 0) target.Insert(i, items[i]);
            else
            {
                if (at != i) target.Move(at, i);
                if (!EqualityComparer<T>.Default.Equals(target[i], items[i])) target[i] = items[i];
            }
        }
    }
}
