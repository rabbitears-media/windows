using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;

namespace RabbitEars.Core;

/// <summary>What a More menu, or a tile's or row's menu, is for.</summary>
public enum MenuSubject { Movie, Episode, Video, Song, Show, Season, Artist, Album, Collection, Channel, Playlist, MusicPlaylist }

/// <summary>A page a Go to row opens; a menu on that page leaves it out.</summary>
public enum MenuGoTo { Show, Season, Artist, Album, Channel }

/// <summary>
/// What a row of a menu does. Download is the downloading client's; a client that draws no
/// download leaves it out of <see cref="MoreMenu.Sections"/>.
/// </summary>
public enum MenuAction
{
    Play, MarkWatched, Favorite,
    StartOverProgress, SkipToNext, ClearProgress,
    StartOver, Dismiss, DismissRun, WatchTogether, Download,
    GoToShow, GoToSeason, GoToArtist, GoToAlbum, GoToChannel,
    AddToPlaylist, AddToStation,
    For,
}

/// <summary>
/// A tile's own first section: what its details have as buttons. Watched is null where there is no watch mark, as on music.
/// PlayWord names Play where a run is started, continued or restarted (<see cref="RunWords"/>); null leaves Play and Resume.
/// </summary>
public sealed record MenuTile(bool Resume, bool? Watched, bool Favorite, string? PlayWord = null);

/// <summary>
/// One row of a menu. On is the state the row reads: Play resumes, the item is watched, is a
/// favorite, or the profile asked for its download. For holds its choices, the current one checked.
/// </summary>
public sealed record MenuEntry(MenuAction Action, bool On = false)
{
    /// <summary>What a Play that starts, continues or restarts a run says in place of Play and Resume.</summary>
    public string? Word { get; init; }

    public IReadOnlyList<ForChoice> Choices { get; init; } = [];

    public ForChoice? Checked { get; init; }

    public string Title => Action switch
    {
        MenuAction.Play => Word ?? (On ? "Resume" : "Play"),
        MenuAction.MarkWatched => On ? "Mark as Unwatched" : "Mark as Watched",
        MenuAction.Favorite => On ? "Unfavorite" : "Favorite",
        MenuAction.StartOverProgress or MenuAction.StartOver => "Start over",
        MenuAction.SkipToNext => "Skip to next",
        MenuAction.ClearProgress => "Clear progress",
        MenuAction.Dismiss or MenuAction.DismissRun => "Dismiss",
        MenuAction.WatchTogether => "Watch Together",
        MenuAction.Download => On ? "Remove download" : "Download",
        MenuAction.GoToShow => "Go to show",
        MenuAction.GoToSeason => "Go to season",
        MenuAction.GoToArtist => "Go to artist",
        MenuAction.GoToAlbum => "Go to album",
        MenuAction.GoToChannel => "Go to channel",
        MenuAction.AddToPlaylist => "Add to playlist",
        MenuAction.AddToStation => "Add to station",
        _ => "For",
    };

    public bool Equals(MenuEntry? other) =>
        other is not null && Action == other.Action && On == other.On && Word == other.Word && Checked == other.Checked && Choices.SequenceEqual(other.Choices);

    public override int GetHashCode() => HashCode.Combine(Action, On, Word, Checked);
}

/// <summary>
/// The sections of a More menu in the order every client draws them, each non-empty, a divider
/// between two; a tile's or row's menu leads with its own section, then the same sections.
/// </summary>
public static class MoreMenu
{
    /// <param name="inProgress">A movie, episode or video with a resume position: Start over and Dismiss.</param>
    /// <param name="hasProgress">A playlist or collection with a place kept that is not finished.</param>
    /// <param name="downloads">Whether this client downloads and the subject can be downloaded.</param>
    /// <param name="here">The pages the menu is on, whose Go to it leaves out.</param>
    /// <param name="audience">The mark For checks: a title's, an episode's or season's show's, a video's channel's.</param>
    /// <param name="tile">Present for a tile's or row's menu.</param>
    /// <param name="watchTogether">Whether Watch Together can open here.</param>
    /// <param name="downloaded">Whether the profile asked to download it: Download reads Remove download.</param>
    /// <param name="runs">Whether the server has runs: a playlist's or collection's place is dismissed rather than cleared.</param>
    /// <param name="run">A show, season, playlist or collection whose run is active: Dismiss ends it.</param>
    /// <param name="dismiss">A tile of Continue watching or Next up: Dismiss takes its title out of both.</param>
    public static IReadOnlyList<IReadOnlyList<MenuEntry>> Sections(MenuSubject subject, bool adult, bool inProgress = false, bool hasProgress = false,
        bool downloads = false, IReadOnlyCollection<MenuGoTo>? here = null, Audience? audience = null, MenuTile? tile = null, bool watchTogether = false,
        bool downloaded = false, bool runs = false, bool run = false, bool dismiss = false)
    {
        var watchable = subject is not (MenuSubject.Song or MenuSubject.Artist or MenuSubject.Album or MenuSubject.MusicPlaylist);
        var sections = new List<IReadOnlyList<MenuEntry>>();
        if (tile is not null)
        {
            List<MenuEntry> top = [new(MenuAction.Play, tile.Resume)];
            if (watchable && tile.Watched is { } watched) top.Add(new(MenuAction.MarkWatched, watched));
            top.Add(new(MenuAction.Favorite, tile.Favorite));
            top[0] = top[0] with { Word = tile.PlayWord };
            sections.Add(top);
        }
        if (subject is MenuSubject.Collection or MenuSubject.Playlist && hasProgress)
            sections.Add([new(MenuAction.StartOverProgress), new(MenuAction.SkipToNext), new(runs ? MenuAction.DismissRun : MenuAction.ClearProgress)]);
        var first = new List<MenuEntry>();
        var item = subject is MenuSubject.Movie or MenuSubject.Episode or MenuSubject.Video;
        if (item && inProgress) first.AddRange([new(MenuAction.StartOver), new(MenuAction.Dismiss)]);
        else if (item && dismiss) first.Add(new(MenuAction.Dismiss));
        else if (subject is MenuSubject.Show or MenuSubject.Season && run) first.Add(new(MenuAction.DismissRun));
        if (watchable && watchTogether) first.Add(new(MenuAction.WatchTogether));
        if (downloads) first.Add(new(MenuAction.Download, downloaded));
        sections.Add(first);
        sections.Add([
            .. GoTo(subject).Where(g => here?.Contains(g) != true).Select(g => new MenuEntry(g switch
            {
                MenuGoTo.Show => MenuAction.GoToShow,
                MenuGoTo.Season => MenuAction.GoToSeason,
                MenuGoTo.Artist => MenuAction.GoToArtist,
                MenuGoTo.Album => MenuAction.GoToAlbum,
                _ => MenuAction.GoToChannel,
            })),
            .. adult ? [new MenuEntry(MenuAction.AddToPlaylist), new MenuEntry(MenuAction.AddToStation)] : Array.Empty<MenuEntry>(),
        ]);
        if (adult && ForChoices(subject) is { } choices)
        {
            var channel = subject is MenuSubject.Video or MenuSubject.Channel;
            // An unmarked title goes by its rating; an unmarked channel is for adults.
            var mark = audience ?? (channel ? Audience.Adults : null);
            sections.Add([new(MenuAction.For) { Choices = choices, Checked = choices.FirstOrDefault(c => c.Audience == mark) }]);
        }
        return [.. sections.Where(s => s.Count > 0)];
    }

    /// <summary>A tile's Play or Resume, which a TV remote's Play key runs; null where the menu offers neither.</summary>
    public static MenuEntry? Play(IEnumerable<IEnumerable<MenuEntry>> sections) =>
        sections.SelectMany(s => s).FirstOrDefault(e => e.Action == MenuAction.Play);

    /// <summary>The pages a subject's Go to rows open, in order.</summary>
    private static MenuGoTo[] GoTo(MenuSubject subject) => subject switch
    {
        MenuSubject.Episode => [MenuGoTo.Show, MenuGoTo.Season],
        MenuSubject.Song => [MenuGoTo.Artist, MenuGoTo.Album],
        MenuSubject.Video => [MenuGoTo.Channel],
        MenuSubject.Season => [MenuGoTo.Show],
        MenuSubject.Album => [MenuGoTo.Artist],
        _ => [],
    };

    /// <summary>Who For may say it is for: a title through its rating too, a channel or video only by its mark.</summary>
    private static IReadOnlyList<ForChoice>? ForChoices(MenuSubject subject) => subject switch
    {
        MenuSubject.Movie or MenuSubject.Show or MenuSubject.Season or MenuSubject.Episode => ForChoice.Titles,
        MenuSubject.Video or MenuSubject.Channel => ForChoice.Channels,
        _ => null,
    };
}
