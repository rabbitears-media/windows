using System.Collections.ObjectModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Shell;

/// <summary>A top-level section: a sidebar row on the desktop, a tab on the Xbox. Glyph is a Segoe icon font code point.</summary>
public sealed record ShellSection(string Title, string Glyph, Route Route);

/// <summary>
/// The sections the server has something for, in the Apple clients' order: Home, then TV, Movies,
/// Music and YouTube each when a library of its kind exists. Every section shows while the kinds
/// are unknown.
/// </summary>
public sealed class ShellViewModel : ScreenViewModel
{
    private static readonly ShellSection Home = new("Home", "\uE80F", new HomeRoute());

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
        FollowLive(signedIn.Live, EventKind.Library, _ => true);
    }

    public ObservableCollection<ShellSection> Sections { get; }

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
    }
}
