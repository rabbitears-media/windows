using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Shell;

/// <summary>A top-level section: a sidebar row on the desktop, a tab on the Xbox. Glyph is a Segoe icon font code point.</summary>
public sealed record ShellSection(string Title, string Glyph, Route Route);

/// <summary>The profile browsing, as the Xbox's profile button shows it: the picture, else the initial on the color.</summary>
public sealed record ProfileBadge(string Name, string Initial, string Color, string? AvatarUrl, string AccessibleName);

/// <summary>
/// The sections the server has something for, in the Apple clients' order: Home, then TV, Movies,
/// Music and YouTube each when a library of its kind exists. Every section shows while the kinds
/// are unknown. The Xbox's tabs end with Search, as the TV clients' do.
/// </summary>
public sealed partial class ShellViewModel : ScreenViewModel
{
    private static readonly ShellSection Home = new("Home", "\uE80F", new HomeRoute());

    private static readonly ShellSection Search = new("Search", "\uE721", new SearchRoute());

    private static readonly (LibraryKind Kind, ShellSection Section)[] Libraries =
    [
        (LibraryKind.Tv, new("TV", "\uE7F4", new LibraryRoute(LibraryKind.Tv))),
        (LibraryKind.Movies, new("Movies", "\uE8B2", new LibraryRoute(LibraryKind.Movies))),
        (LibraryKind.Music, new("Music", "\uEC4F", new MusicRoute())),
        (LibraryKind.Youtube, new("YouTube", "\uE714", new YouTubeRoute())),
    ];

    private readonly SignedIn signedIn;

    public ShellViewModel(SignedIn signedIn)
    {
        this.signedIn = signedIn;
        Sections = [Home, .. Libraries.Select(l => l.Section)];
        Tabs = [.. Sections, Search];
        FollowLive(signedIn.Live, EventKind.Library, _ => true);
        ShowProfile();
        signedIn.MeChanged += ShowProfile;
    }

    public ObservableCollection<ShellSection> Sections { get; }

    /// <summary>The sections, then Search.</summary>
    public ObservableCollection<ShellSection> Tabs { get; }

    /// <summary>Null while Me lists no profile browsing.</summary>
    [ObservableProperty]
    public partial ProfileBadge? Profile { get; private set; }

    public SignedIn SignedIn => signedIn;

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

    public override void Dispose()
    {
        signedIn.MeChanged -= ShowProfile;
        base.Dispose();
    }

    private void ShowProfile()
    {
        var me = signedIn.Me;
        Profile = me.Profiles?.FirstOrDefault(p => p.Id == me.ActiveProfileId) is { } p
            ? new ProfileBadge(p.Name ?? "", SessionText.Initial(p.Name ?? ""), SessionText.Color(p), p.AvatarUrl, $"Profile: {p.Name}")
            : null;
    }
}
