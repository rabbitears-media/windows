using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Browse;

/// <summary>
/// Search as the text is typed: a pause of <see cref="Debounce"/> after the last key asks the server,
/// and an answer to an older text is dropped. Blank text asks nothing and shows nothing.
/// </summary>
public sealed partial class SearchViewModel : ScreenViewModel
{
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private readonly SignedIn signedIn;
    private readonly WatchReader reader;
    private readonly bool ready;
    private CancellationTokenSource? pending;

    public SearchViewModel(SignedIn signedIn, SearchRoute route)
    {
        this.signedIn = signedIn;
        reader = new WatchReader(signedIn);
        Query = route.Query ?? "";
        ready = true;
    }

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

    partial void OnQueryChanged(string value)
    {
        if (!ready) return;
        pending?.Cancel();
        var cancel = (pending = new CancellationTokenSource()).Token;
        _ = RunAsync(value, cancel, delay: true);
    }

    protected override Task LoadAsync(CancellationToken cancel) => SearchAsync(Query, cancel);

    public override void Dispose()
    {
        pending?.Cancel();
        base.Dispose();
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
        catch (Exception e)
        {
            if (!cancel.IsCancellationRequested) SearchError = Describe(e);
        }
        finally
        {
            if (!cancel.IsCancellationRequested) IsSearching = false;
        }
    }

    private async Task SearchAsync(string text, CancellationToken cancel)
    {
        var q = text.Trim();
        if (q.Length == 0)
        {
            Sections.Clear();
            NoResultsText = null;
            return;
        }
        var found = await signedIn.Api.Search.GetAsync(r => r.QueryParameters.Q = q, cancel);
        reader.Reset();
        var shows = (found?.Shows ?? []).Concat(found?.Episodes ?? []).Where(i => i.Id is not null).ToList();
        var movies = (found?.Movies ?? []).Where(i => i.Id is not null).ToList();
        var marks = await reader.ReadAsync(movies.Concat(shows), cancel);
        cancel.ThrowIfCancellationRequested();
        var today = DateOnly.FromDateTime(signedIn.Time.GetLocalNow().DateTime);
        var sections = new[]
        {
            new CardSection("movies", "Movies", movies.Select(i => Cards.Item(i, marks)).OfType<Card>().ToList()),
            new CardSection("tv", "TV", shows.Select(i => Cards.Item(i, marks)).OfType<Card>().ToList()),
            new CardSection("songs", "Songs", (found?.Songs ?? []).Select(Song).OfType<Card>().ToList()),
            new CardSection("albums", "Albums", (found?.Albums ?? []).Select(Album).OfType<Card>().ToList()),
            new CardSection("artists", "Artists", (found?.Artists ?? []).Select(Artist).OfType<Card>().ToList()),
            new CardSection("videos", "Videos", (found?.Videos ?? []).Select(v => Cards.Video(v, today)).OfType<Card>().ToList()),
            new CardSection("channels", "Channels", (found?.Channels ?? []).Select(Channel).OfType<Card>().ToList()),
            new CardSection("people", "People", (found?.People ?? []).Select(p => Cards.Person(p.Id, p.Name, p.HeadshotUrl)).OfType<Card>().ToList()),
        }.Where(s => s.Cards.Count > 0).ToList();
        Sections.Patch(sections, s => s.Key);
        NoResultsText = sections.Count == 0 ? $"Nothing matches “{q}”." : null;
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
