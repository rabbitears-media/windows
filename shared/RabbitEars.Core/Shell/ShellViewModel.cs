using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Shell;

/// <summary>A top-level section: a sidebar row on the desktop, a tab on the Xbox. Glyph is a Segoe icon font code point.</summary>
public sealed record ShellSection(string Title, string Glyph, Route Route);

/// <summary>
/// The sections the server has something for, in the Apple clients' order: Home, then TV, Movies,
/// Music and YouTube each when a library of its kind exists. Every section shows while the kinds
/// are unknown. The Xbox's tabs end with Search, as the TV clients' do.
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

    public ShellViewModel(SignedIn signedIn)
    {
        this.signedIn = signedIn;
        Sections = [Home, .. Libraries.Select(l => l.Section)];
        Tabs = [.. Sections, Search];
        FollowLive(signedIn.Live, EventKind.Library, _ => true);
        Profile = Browsing();
        signedIn.MeChanged += OnMeChanged;
    }

    /// <summary>The profile browsing, as the desktop's account menu and the Xbox's profile button show it, with a name or picture saved since.</summary>
    [ObservableProperty]
    public partial ProfileRow Profile { get; private set; }

    public ObservableCollection<ShellSection> Sections { get; }

    /// <summary>The sections, then Search.</summary>
    public ObservableCollection<ShellSection> Tabs { get; }

    public SignedIn SignedIn => signedIn;

    /// <summary>The section Ctrl+number shows; null for a library the server has none of, or no such number.</summary>
    public Route? Numbered(int number)
    {
        if (number < 1 || number > NumberedSections.Count) return null;
        var section = NumberedSections[number - 1];
        return section == Stations || Sections.Contains(section) ? section.Route : null;
    }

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
        var kinds = new HashSet<LibraryKind>();
        int? offset = 0;
        while (offset is { } at)
        {
            var page = await signedIn.Api.Libraries.GetAsync(q => { q.QueryParameters.Offset = at; q.QueryParameters.Limit = 200; }, cancel);
            foreach (var library in page?.Items ?? [])
                if (library.Kind is { } kind) kinds.Add(kind);
            offset = page?.NextOffset;
        }
        Sections.Patch([Home, .. Libraries.Where(l => kinds.Contains(l.Kind)).Select(l => l.Section)], s => s.Title);
        Tabs.Patch([.. Sections, Search], s => s.Title);
    }
}
