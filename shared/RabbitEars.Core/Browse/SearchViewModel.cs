using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>
/// Search as the text is typed: a pause of <see cref="Debounce"/> after the last key searches the
/// replica's titles and people, and an answer to an older text is dropped. Blank text searches
/// nothing and shows nothing. A watch change naming a title found marks it again. A song found plays
/// alone (<see cref="SongPlayRequested"/>) rather than opening its album.
/// </summary>
public sealed partial class SearchViewModel : ScreenViewModel
{
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    /// <summary>The most titles of each kind, and people, one search shows.</summary>
    internal const int Limit = 20;

    /// <summary>The longest text searched; the rest is left off.</summary>
    private const int Longest = 200;

    private readonly SignedIn signedIn;
    private readonly bool ready;
    private CancellationTokenSource? pending;
    private Found? found;
    private Dictionary<string, MusicSong> songs = [];

    /// <summary>What one text found: the replica's titles and people with their marks, then the server's music and YouTube once it answers or fails.</summary>
    private sealed record Found(string Query, List<Item> Titles, List<Person> People, Dictionary<Guid, Mark> Marks, SearchResult? Remote = null, bool Answered = false);

    public SearchViewModel(SignedIn signedIn, SearchRoute route)
    {
        this.signedIn = signedIn;
        Query = route.Query ?? "";
        ready = true;
        Follow(signedIn.Sync.Replica.OnChange(c =>
        {
            if (c.Group == ReplicaGroup.Watched && found is { } shown) _ = RemarkAsync(c.Ids, shown);
        }));
    }

    /// <summary>A song chosen in the results, to play alone in the session's music player.</summary>
    public event Action<MusicSong>? SongPlayRequested;

    /// <summary>The text typed; setting it searches after the pause.</summary>
    [ObservableProperty]
    public partial string Query { get; set; }

    /// <summary>Movies, TV, Songs, Albums, Artists, Videos, Channels, People: those with a match, in that order.</summary>
    public ObservableCollection<CardSection> Sections { get; } = [];

    /// <summary>A search is under way (after the pause, until it answers).</summary>
    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    /// <summary>Why the last search failed; null once one answers.</summary>
    [ObservableProperty]
    public partial string? SearchError { get; private set; }

    /// <summary>"Nothing matches “dune”." once a search found nothing; null otherwise.</summary>
    [ObservableProperty]
    public partial string? NoResultsText { get; private set; }

    /// <summary>A song found plays alone; its card's route is its album, which its menu opens.</summary>
    public override bool Plays(Card card) => songs.ContainsKey(card.Key);

    public override void PlayChosen(Card card)
    {
        if (songs.TryGetValue(card.Key, out var song)) SongPlayRequested?.Invoke(song);
    }

    partial void OnQueryChanged(string value)
    {
        if (ready) _ = Run(value, delay: true);
    }

    protected override Task LoadAsync(CancellationToken cancel) => Run(Query, delay: false);

    public override void Dispose()
    {
        pending?.Cancel();
        base.Dispose();
    }

    /// <summary>Searches text, dropping whatever search is under way.</summary>
    private Task Run(string text, bool delay)
    {
        pending?.Cancel();
        return RunAsync(text, (pending = new CancellationTokenSource()).Token, delay);
    }

    private async Task RunAsync(string text, CancellationToken cancel, bool delay)
    {
        try
        {
            if (delay && text.Trim().Length > 0) await Task.Delay(Debounce, signedIn.Time, cancel);
            IsSearching = text.Trim().Length > 0;
            await SearchAsync(text, cancel);
            SearchError = null;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            if (!cancel.IsCancellationRequested) SearchError = "Search isn’t available right now.";
        }
        finally
        {
            if (!cancel.IsCancellationRequested) IsSearching = false;
        }
    }

    private async Task SearchAsync(string text, CancellationToken cancel)
    {
        var trimmed = text.Trim();
        var q = trimmed.Length > Longest ? trimmed[..Longest] : trimmed;
        if (q.Length == 0)
        {
            found = null;
            Show();
            return;
        }
        var remote = RemoteAsync(q, cancel);
        var profile = signedIn.ProfileId;
        var local = await signedIn.Sync.Replica.ReadAsync(db =>
        {
            var (titles, people) = CatalogRows.Search(db, profile, q, Limit);
            return new Found(q, titles, people, ReplicaMarks.Read(db, profile, titles));
        });
        cancel.ThrowIfCancellationRequested();
        found = local;
        Show();
        var answer = await remote;
        cancel.ThrowIfCancellationRequested();
        found = found with { Remote = answer, Answered = true };
        Show();
    }

    /// <summary>
    /// shortcut: songs, albums, artists, videos and channels still come from the server's search, and
    /// are left out when it cannot answer; search them in the replica once its music and YouTube rows land.
    /// </summary>
    private async Task<SearchResult?> RemoteAsync(string q, CancellationToken cancel)
    {
        try
        {
            return await signedIn.Api.Search.GetAsync(r => r.QueryParameters.Q = q, cancel);
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Marks the titles shown again when a watch change names one; hidden, searches again once shown.</summary>
    private async Task RemarkAsync(IReadOnlySet<Guid>? ids, Found shown)
    {
        var profile = signedIn.ProfileId;
        var marks = await signedIn.Sync.Replica.ReadAsync(db =>
            ids is null || ReplicaMarks.Moved(db, ids).Overlaps(shown.Titles.Select(i => i.Id!.Value)) ? ReplicaMarks.Read(db, profile, shown.Titles) : null);
        if (marks is null || found?.Query != shown.Query) return;
        if (!IsShown)
        {
            Changed();
            return;
        }
        found = found with { Marks = marks };
        Show();
    }

    private void Show()
    {
        if (found is not { } f)
        {
            Sections.Clear();
            songs = [];
            NoResultsText = null;
            return;
        }
        var r = f.Remote;
        var today = DateOnly.FromDateTime(signedIn.Time.GetLocalNow().DateTime);
        var tv = f.Titles.Where(i => i.Kind == ItemKind.Episode).Concat(f.Titles.Where(i => i.Kind == ItemKind.Show));
        songs = (r?.Songs ?? []).Where(s => s.Id is not null && s.AlbumId is not null).DistinctBy(s => s.Id).ToDictionary(s => s.Id!.Value.ToString());
        var sections = new[]
        {
            new CardSection("movies", "Movies", f.Titles.Where(i => i.Kind == ItemKind.Movie).Select(i => Cards.Item(i, f.Marks)).OfType<Card>().ToList()),
            new CardSection("tv", "TV", tv.Select(i => Cards.Item(i, f.Marks)).OfType<Card>().ToList()),
            new CardSection("songs", "Songs", (r?.Songs ?? []).Select(Song).OfType<Card>().ToList()),
            new CardSection("albums", "Albums", (r?.Albums ?? []).Select(Album).OfType<Card>().ToList()),
            new CardSection("artists", "Artists", (r?.Artists ?? []).Select(Artist).OfType<Card>().ToList()),
            new CardSection("videos", "Videos", (r?.Videos ?? []).Select(v => Cards.Video(v, today)).OfType<Card>().ToList()),
            new CardSection("channels", "Channels", (r?.Channels ?? []).Select(Channel).OfType<Card>().ToList()),
            new CardSection("people", "People", f.People.Select(p => Cards.Person(p.Id, p.Name, p.HeadshotUrl)).OfType<Card>().ToList()),
        }.Where(s => s.Cards.Count > 0).ToList();
        Sections.Patch(sections, s => s.Key);
        NoResultsText = sections.Count == 0 && f.Answered ? $"Nothing matches “{f.Query}”." : null;
    }

    private static Card? Song(MusicSong song) =>
        song is { Id: { } id, AlbumId: { } album }
            ? new Card(id.ToString(), song.Title ?? "", Words.Join(song.ArtistName, song.AlbumTitle), song.PosterUrl, CardShape.Square, WatchSteps.Watched, new AlbumRoute(album))
            {
                Add = new(PlaylistKind.Music, id),
            }
            : null;

    private static Card? Album(MusicAlbum album) =>
        album.Id is { } id
            ? new Card(id.ToString(), album.Title ?? "", Words.Join(album.ArtistName, album.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture)), album.PosterUrl,
                CardShape.Square, WatchSteps.Watched, new AlbumRoute(id))
            : null;

    private static Card? Artist(MusicArtist artist) =>
        artist.Id is { } id
            ? new Card(id.ToString(), artist.Name ?? "", null, artist.PosterUrl, CardShape.Circle, WatchSteps.Watched, new ArtistRoute(id))
            : null;

    private static Card? Channel(YouTubeChannel channel) =>
        channel.Id is { } id
            ? new Card(id.ToString(), channel.Title ?? "", channel.VideoCount is { } n ? Words.Count(n, "video") : null, channel.PosterUrl, CardShape.Square,
                channel.WatchStep ?? WatchSteps.Watched, new ChannelRoute(id))
            : null;
}
