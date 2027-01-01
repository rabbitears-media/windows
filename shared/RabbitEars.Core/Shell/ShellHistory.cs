namespace RabbitEars.Core.Shell;

/// <summary>A page of the history: its route and the view model it shows, kept while it can be gone back or forward to.</summary>
public sealed record Visit(Route Route, ScreenViewModel Screen);

/// <summary>
/// Where the signed-in window has been, kept per section as on macOS: the section's pages up to the one in view, and the
/// pages gone back over, for Forward. A section left shows again as it was left; choosing the section in view again goes
/// back to its first page. Opening a page forgets the way forward. A player, and a page that closes itself, are never gone
/// forward to. Each change returns the view models no page reaches any more, for the caller to dispose once it shows
/// <see cref="Current"/>.
/// </summary>
public sealed class ShellHistory(Func<Route, ScreenViewModel> create)
{
    private readonly Dictionary<Route, Pages> kept = [];
    private Pages? pages;

    /// <summary>The route of the section in view, as the sidebar marks it.</summary>
    public Route? Section { get; private set; }

    public Visit? Current => pages?.Current;

    public bool CanGoBack => pages is { Behind.Count: > 0 };

    public bool CanGoForward => pages is { Ahead.Count: > 0 };

    /// <summary>A player fills the window, which takes no navigation but its own.</summary>
    public bool PlayerShown => Current?.Route is PlayerRoute or StationPlayerRoute;

    /// <summary>Shows section as it was left, at its first page on a first visit; the section in view goes back to its first page.</summary>
    public IReadOnlyList<ScreenViewModel> Show(Route section)
    {
        if (pages is not null && section == Section) return pages.Reset();
        if (pages is not null) kept[Section!] = pages;
        Section = section;
        pages = kept.Remove(section, out var left) ? left : new Pages(Open(section));
        return [];
    }

    /// <summary>Shows route as a section with nothing to go back or forward to, forgetting every section's pages.</summary>
    public IReadOnlyList<ScreenViewModel> Start(Route route)
    {
        var dropped = Clear();
        Section = route;
        pages = new Pages(Open(route));
        return dropped;
    }

    /// <summary>Opens route over the page in view, in the section in view.</summary>
    public IReadOnlyList<ScreenViewModel> Go(Route route)
    {
        var shown = pages ?? throw new InvalidOperationException("No section is shown.");
        var dropped = shown.Ahead.Select(v => v.Screen).ToList();
        shown.Ahead.Clear();
        shown.Behind.Add(shown.Current);
        shown.Current = Open(route);
        return dropped;
    }

    /// <summary>Back to the page before, keeping the page left for Forward unless it is a player.</summary>
    public IReadOnlyList<ScreenViewModel> Back() => Leave(keep: !PlayerShown);

    /// <summary>Back to the page before, for a page that closes itself, as a player that ends or an editor that saves.</summary>
    public IReadOnlyList<ScreenViewModel> Close() => Leave(keep: false);

    public IReadOnlyList<ScreenViewModel> Forward()
    {
        if (pages is not { Ahead.Count: > 0 } shown) return [];
        shown.Behind.Add(shown.Current);
        shown.Current = shown.Ahead[^1];
        shown.Ahead.RemoveAt(shown.Ahead.Count - 1);
        return [];
    }

    /// <summary>Forgets every page of every section.</summary>
    public IReadOnlyList<ScreenViewModel> Clear()
    {
        var dropped = kept.Values.Append(pages).OfType<Pages>().SelectMany(p => p.All()).ToList();
        kept.Clear();
        pages = null;
        Section = null;
        return dropped;
    }

    private IReadOnlyList<ScreenViewModel> Leave(bool keep)
    {
        if (pages is not { Behind.Count: > 0 } shown) return [];
        var left = shown.Current;
        shown.Current = shown.Behind[^1];
        shown.Behind.RemoveAt(shown.Behind.Count - 1);
        if (keep)
        {
            shown.Ahead.Add(left);
            return [];
        }
        // What lay ahead was reached through the page left.
        List<ScreenViewModel> dropped = [left.Screen, .. shown.Ahead.Select(v => v.Screen)];
        shown.Ahead.Clear();
        return dropped;
    }

    private Visit Open(Route route) => new(route, create(route));

    private sealed class Pages(Visit first)
    {
        public List<Visit> Behind { get; } = [];

        /// <summary>Nearest last.</summary>
        public List<Visit> Ahead { get; } = [];

        public Visit Current { get; set; } = first;

        public IEnumerable<ScreenViewModel> All() => Behind.Append(Current).Concat(Ahead).Select(v => v.Screen);

        public IReadOnlyList<ScreenViewModel> Reset()
        {
            var first = Behind.Count > 0 ? Behind[0] : Current;
            var dropped = All().Where(s => s != first.Screen).ToList();
            Behind.Clear();
            Ahead.Clear();
            Current = first;
            return dropped;
        }
    }
}
