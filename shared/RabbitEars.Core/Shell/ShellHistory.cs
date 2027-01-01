namespace RabbitEars.Core.Shell;

/// <summary>A page of the history: its route and the view model it shows, kept while it can be gone back or forward to.</summary>
public sealed record Visit(Route Route, ScreenViewModel Screen);

/// <summary>
/// Where the signed-in window has been, kept per section as on macOS: the section's pages up to the one in view, and the
/// pages gone back over, for Forward. A section left shows again as it was left; choosing the section in view again goes
/// back to its first page. Opening a page forgets the way forward. A player, and a page that closes itself, are never gone
/// forward to. A player set aside for picture in picture plays on outside the pages, whatever the window browses, until
/// it returns over the page in view or ends; another player opening ends it. Each change returns the view models no
/// page reaches any more, for the caller to dispose once it shows <see cref="Current"/>.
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
    public bool PlayerShown => Current?.Route is { } route && IsPlayer(route);

    /// <summary>The player picture in picture plays, set aside from the pages; null while none is.</summary>
    public Visit? Aside { get; private set; }

    /// <summary>Sets the player in view aside, still playing, and goes back to the page before it.</summary>
    public IReadOnlyList<ScreenViewModel> SetAside()
    {
        if (!PlayerShown || !CanGoBack) return [];
        var player = Current!;
        var dropped = Close().Where(s => s != player.Screen).ToList();
        Aside = player;
        return dropped;
    }

    /// <summary>Shows the player set aside again, over the page in view.</summary>
    public IReadOnlyList<ScreenViewModel> Return()
    {
        if (Aside is not { } player) return [];
        Aside = null;
        return Push(player);
    }

    /// <summary>Drops the player set aside, as its window closes or it closes itself.</summary>
    public IReadOnlyList<ScreenViewModel> EndAside()
    {
        if (Aside is not { } player) return [];
        Aside = null;
        return [player.Screen];
    }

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

    /// <summary>Opens route over the page in view, in the section in view; a player ends the one set aside, as one video plays at a time.</summary>
    public IReadOnlyList<ScreenViewModel> Go(Route route)
    {
        var dropped = Push(Open(route));
        return IsPlayer(route) ? [.. dropped, .. EndAside()] : dropped;
    }

    /// <summary>Opens route in place of the page in view: Back skips the page replaced, which is not gone forward to.</summary>
    public IReadOnlyList<ScreenViewModel> Replace(Route route)
    {
        var shown = pages ?? throw new InvalidOperationException("No section is shown.");
        var dropped = shown.Ahead.Select(v => v.Screen).Prepend(shown.Current.Screen).ToList();
        shown.Ahead.Clear();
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

    /// <summary>Forgets every page of every section, and the player set aside.</summary>
    public IReadOnlyList<ScreenViewModel> Clear()
    {
        var dropped = kept.Values.Append(pages).OfType<Pages>().SelectMany(p => p.All()).Concat(EndAside()).ToList();
        kept.Clear();
        pages = null;
        Section = null;
        return dropped;
    }

    private static bool IsPlayer(Route route) => route is PlayerRoute or StationPlayerRoute;

    private IReadOnlyList<ScreenViewModel> Push(Visit visit)
    {
        var shown = pages ?? throw new InvalidOperationException("No section is shown.");
        var dropped = shown.Ahead.Select(v => v.Screen).ToList();
        shown.Ahead.Clear();
        shown.Behind.Add(shown.Current);
        shown.Current = visit;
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
