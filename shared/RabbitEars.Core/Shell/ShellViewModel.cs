using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Shell;

/// <summary>A top-level section: a sidebar row on the desktop, a tab on the Xbox. Glyph is a Segoe icon font code point.</summary>
public sealed record ShellSection(string Title, string Glyph, Route Route)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Title;
}

/// <summary>A heading over the sidebar's playlists or stations.</summary>
public sealed record SidebarHeader(string Title);

/// <summary>A playlist or one of the adult's own stations in the sidebar; Route is its page.</summary>
public sealed record SidebarList(Guid Id, string Name, bool IsShared, bool IsSmart, Route Route);

/// <summary>
/// The sections the server has something for, in the Apple clients' order: Home, then TV, Movies,
/// Music and YouTube each when the replica holds a library of its kind, read again on each library
/// change. Every section shows while the kinds are unknown, as before the first snapshot. The Xbox's
/// tabs end with Search, as the TV clients' do. With <c>lists</c>, as on the desktop, the
/// <see cref="Sidebar"/> goes on with Stations, as the macOS sidebar's libraries end, then the
/// profile's playlists, and an adult's own stations, each under a heading, read again when they change.
/// </summary>
public sealed partial class ShellViewModel : ScreenViewModel
{
    private static readonly ShellSection Home = new("Home", "\uE80F", new HomeRoute());
    private static readonly ShellSection Tv = new("TV", "\uE7F4", new LibraryRoute(LibraryKind.Tv));
    private static readonly ShellSection Movies = new("Movies", "\uE8B2", new LibraryRoute(LibraryKind.Movies));
    private static readonly ShellSection Music = new("Music", "\uEC4F", new MusicRoute());
    private static readonly ShellSection YouTube = new("YouTube", "\uE714", new YouTubeRoute());
    private static readonly ShellSection Stations = new("Stations", "\uE774", new StationsRoute());

    private static readonly ShellSection Search = new("Search", "\uE721", new SearchRoute());

    private static readonly (LibraryKind Kind, ShellSection Section)[] Libraries =
    [
        (LibraryKind.Tv, Tv),
        (LibraryKind.Movies, Movies),
        (LibraryKind.Music, Music),
        (LibraryKind.Youtube, YouTube),
    ];

    /// <summary>The sections Ctrl+1 to Ctrl+6 show, in the macOS order.</summary>
    public static IReadOnlyList<ShellSection> NumberedSections { get; } = [Home, Movies, Tv, Music, YouTube, Stations];

    private readonly SignedIn signedIn;

    private readonly bool lists;

    public ShellViewModel(SignedIn signedIn, bool lists = false)
    {
        this.signedIn = signedIn;
        this.lists = lists;
        Sections = [Home, .. Libraries.Select(l => l.Section)];
        Tabs = [.. Sections, Search];
        Sidebar = lists ? [.. Sections, Stations] : [.. Sections];
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Library);
        if (lists)
        {
            FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Playlists);
            FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Stations);
        }
        Profile = Browsing();
        signedIn.MeChanged += OnMeChanged;
    }

    /// <summary>The profile browsing, as the desktop's account menu and the Xbox's profile button show it, with a name or picture saved since.</summary>
    [ObservableProperty]
    public partial ProfileRow Profile { get; private set; }

    public ObservableCollection<ShellSection> Sections { get; }

    /// <summary>The sections, then Search.</summary>
    public ObservableCollection<ShellSection> Tabs { get; }

    /// <summary>The sections, Stations, then the lists' <see cref="SidebarHeader"/>s and <see cref="SidebarList"/>s; only the sections unless made with lists.</summary>
    public ObservableCollection<object> Sidebar { get; }

    /// <summary>Home when section is a playlist or station the sidebar no longer lists; null when it stays.</summary>
    public Route? Vanished(Route? section) =>
        section is PlaylistRoute or StationRoute && !Sidebar.OfType<SidebarList>().Any(l => l.Route == section) ? new HomeRoute() : null;

    public SignedIn SignedIn => signedIn;

    /// <summary>The section Ctrl+number shows; null for a library the server has none of, or no such number.</summary>
    public Route? Numbered(int number)
    {
        if (number < 1 || number > NumberedSections.Count) return null;
        var section = NumberedSections[number - 1];
        return section == Stations || Sections.Contains(section) ? section.Route : null;
    }

    /// <summary>A sidebar playlist's right-click menu: its playlist's own view model (<see cref="PlaylistViewModel.ReadMenuAsync"/>).</summary>
    public Task<PlaylistViewModel> ReadMenuAsync(SidebarList playlist) => PlaylistViewModel.ReadMenuAsync(signedIn, playlist.Id);

    private void OnMeChanged() => Profile = Browsing();

    private ProfileRow Browsing() =>
        signedIn.Me.Profiles?.FirstOrDefault(p => p.Id == signedIn.Me.ActiveProfileId && !string.IsNullOrEmpty(p.Name)) is { } profile
            ? WhoViewModel.Row(profile)
            : new ProfileRow(Guid.Empty, "", "", SessionText.Color(null, null), null, false, "");

    public override void Dispose()
    {
        signedIn.MeChanged -= OnMeChanged;
        base.Dispose();
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var (profile, adult) = (signedIn.ProfileId, lists && signedIn.IsAdult());
        HashSet<LibraryKind?>? kinds;
        List<Playlist> playlists = [];
        List<Station> stations = [];
        try
        {
            (kinds, playlists, stations) = await signedIn.Sync.Replica.ReadAsync(db => (
                db.Rows("SELECT DISTINCT kind FROM library", r => ReplicaRows.Known<LibraryKind>(r.IsDBNull(0) ? null : r.GetString(0))).ToHashSet(),
                lists ? PlaylistRows.Names(db, profile) : [],
                adult ? StationRows.Own(db, profile) : []));
        }
        catch (Exception e) when (e is ReplicaException or SqliteException)
        {
            kinds = null;
        }
        Sections.Patch([Home, .. Libraries.Where(l => kinds?.Contains(l.Kind) != false).Select(l => l.Section)], s => s.Title);
        Tabs.Patch([.. Sections, Search], s => s.Title);
        List<object> sidebar = lists ? [.. Sections, Stations] : [.. Sections];
        if (adult || playlists.Count > 0)
            sidebar.AddRange([new SidebarHeader("Playlists"), .. playlists.Select(p => new SidebarList(p.Id!.Value, p.Name!, p.Shared == true, p.Smart == true, new PlaylistRoute(p.Id.Value)))]);
        if (stations.Count > 0)
            sidebar.AddRange([new SidebarHeader("Stations"), .. stations.Select(s => new SidebarList(s.Id!.Value, s.Name!, false, s.Smart == true, new StationRoute(s.Id.Value)))]);
        Sidebar.Patch(sidebar, o => o is ShellSection section ? section.Route : o is SidebarList list ? list.Route : o);
    }
}
