using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.YouTube;

/// <summary>
/// A video's page, read from the replica: Play (Resume), the watched toggle, the channel's link,
/// the videos just after and before it, and more from its channel. No route opens it yet: see
/// YouTubeCards.Video.
/// </summary>
public sealed partial class VideoViewModel : ScreenViewModel
{
    private const int MoreCount = 12;

    private readonly SignedIn signedIn;
    private readonly Guid id;
    private Guid? channelId;
    private IReadOnlySet<Guid> shown = new HashSet<Guid>();
    private Verdict? verdict;
    private bool asking;
    private Func<Task<CapabilitySnapshot>>? snapshot;

    public VideoViewModel(SignedIn signedIn, Guid videoId)
    {
        this.signedIn = signedIn;
        id = videoId;
        Adds = AddTarget.ByRoute(new VideoRoute(videoId))!;
        var replica = signedIn.Sync.Replica;
        FollowReplica(replica, ReplicaGroup.Library);
        FollowReplica(replica, ReplicaGroup.Watched, c => c.Ids is not { } ids || shown.Overlaps(ids));
        FollowReplica(replica, ReplicaGroup.Favorites, c => c.Ids?.Contains(id) != false);
        Follow(signedIn.OnReach(() =>
        {
            OnPropertyChanged(nameof(PlaysNow));
            PlayCommand.NotifyCanExecuteChanged();
            _ = PlayabilityAsync();
        }));
    }

    /// <summary>The capabilities this device plays with, as the player sends them: set before the page shows. Without it no playability is asked.</summary>
    public void Attach(Func<Task<CapabilitySnapshot>> snapshot) => this.snapshot = snapshot;

    public Guid VideoId => id;

    /// <summary>Play can start now: off while the video needs a server that doesn't answer.</summary>
    public bool PlaysNow => signedIn.Plays(id);

    /// <summary>What Add to playlist and Add to station add: the video.</summary>
    public AddTarget Adds { get; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>"12m 5s · 3 days ago".</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = "";

    /// <summary>"12m 5s · 3 days ago · 7m left": <see cref="Line"/> with the time left while the video is in progress.</summary>
    [ObservableProperty]
    public partial string Facts { get; private set; } = "";

    /// <summary>The channel's title, a link to its page.</summary>
    [ObservableProperty]
    public partial string ChannelTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string? Overview { get; private set; }

    [ObservableProperty]
    public partial string? Artwork { get; private set; }

    /// <summary>"1080p", or null when the server does not know.</summary>
    [ObservableProperty]
    public partial string? Quality { get; private set; }

    /// <summary>What the file plays as: resolution, HDR, the default audio, the subtitle languages, each with its glyph.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<FormatPart> FormatParts { get; private set; } = [];

    /// <summary>Whether the server plays it as is, which its line says in green rather than gold.</summary>
    [ObservableProperty]
    public partial bool PlayabilityDirect { get; private set; }

    /// <summary>"Direct play on this device", as the server answers; "" until it does, and when it can't.</summary>
    [ObservableProperty]
    public partial string PlayabilityLine { get; private set; } = "";

    /// <summary>The Details block, in order: Chapters, Subtitles, Video, Added; a row the video lacks is left out.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DetailRow> Details { get; private set; } = [];

    /// <summary>The video on YouTube, for Open on YouTube; null when the replica holds no YouTube id for it.</summary>
    [ObservableProperty]
    public partial Uri? SourceUri { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatchLabel))]
    public partial int WatchStep { get; private set; }

    public string WatchLabel => WatchSteps.ButtonLabel(WatchStep);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteLabel))]
    public partial bool IsFavorite { get; private set; }

    public string FavoriteLabel => IsFavorite ? "Unfavorite" : "Favorite";

    /// <summary>"Resume" from a resume position, else "Play".</summary>
    [ObservableProperty]
    public partial string PlayLabel { get; private set; } = "Play";

    /// <summary>Why the watched toggle failed, as a person reads it; null once it succeeds.</summary>
    [ObservableProperty]
    public partial string? Alert { get; private set; }

    /// <summary>The channel's video after this one in publish order, headed "Next video"; null for none.</summary>
    [ObservableProperty]
    public partial Card? Next { get; private set; }

    /// <summary>The channel's video before this one, headed "Previous video"; null for none.</summary>
    [ObservableProperty]
    public partial Card? Previous { get; private set; }

    /// <summary>"More from Veritasium".</summary>
    [ObservableProperty]
    public partial string MoreTitle { get; private set; } = "";

    /// <summary>The channel's newest videos but this one.</summary>
    public ObservableCollection<Card> MoreFromChannel { get; } = [];

    /// <summary>Plays from the profile's resume position, as the player reads it.</summary>
    [RelayCommand(CanExecute = nameof(PlaysNow))]
    private void Play()
    {
        if (PlaysNow) signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(id)));
    }

    [RelayCommand]
    private void OpenChannel()
    {
        if (channelId is { } channel) signedIn.Navigator.Go(new ChannelRoute(channel));
    }

    [RelayCommand]
    private void Open(Card card) => signedIn.Navigator.Go(card.Route);

    /// <summary>Opens a neighbor in place of this page, so Back skips the pages stepped through.</summary>
    [RelayCommand]
    private void ReplaceWith(Card card) => signedIn.Navigator.Replace(card.Route);

    /// <summary>Queues the mark: the replica takes it at once, which reloads the page.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleWatchedAsync()
    {
        try
        {
            await signedIn.Sync.Queue.PutWatchStateAsync(WatchSteps.Toggled(WatchStep), id, signedIn.ProfileId);
        }
        catch (Exception e)
        {
            Alert = Describe(e);
            return;
        }
        Alert = null;
    }

    /// <summary>Queues the star: the replica takes it at once, which reloads the page.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleFavoriteAsync()
    {
        try
        {
            await (IsFavorite ? signedIn.Sync.Queue.DeleteFavoriteAsync(id, signedIn.ProfileId) : signedIn.Sync.Queue.PutFavoriteAsync(id, signedIn.ProfileId));
        }
        catch (Exception e)
        {
            Alert = Describe(e);
            return;
        }
        Alert = null;
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var (replica, profile) = (signedIn.Sync.Replica, signedIn.ProfileId);
        var (video, more, previous, next, starred, file) = await replica.ReadAsync<(YouTubeVideo? Video, List<YouTubeVideo> More, YouTubeVideo? Previous, YouTubeVideo? Next, bool Starred, MediaFile? File)>(db =>
        {
            var found = YouTubeRows.Videos(db, profile, new() { Id = id, Open = true }).Rows.FirstOrDefault();
            var starred = CatalogRows.IsFavorite(db, profile, id);
            var file = DetailRows.Files(db, id).FirstOrDefault();
            if (found?.ChannelId is not { } channel) return (found, [], null, null, starred, file);
            var around = YouTubeRows.Neighbors(db, profile, channel, id);
            YouTubeVideo? One(Guid? other) => other is { } video ? YouTubeRows.Videos(db, profile, new() { Id = video }).Rows.FirstOrDefault() : null;
            return (found, YouTubeRows.Videos(db, profile, new() { ChannelId = channel, Limit = MoreCount + 1 }).Rows, One(around.Previous), One(around.Next), starred, file);
        });
        if (video is null) throw new ApiFailure(404, "not_found", "This video isn’t in the library.");
        var today = YouTubeCards.Today(signedIn.Time);
        var others = more.Where(v => v.Id != id).Take(MoreCount).ToList();
        channelId = video.ChannelId;
        Title = video.Title ?? "";
        Line = Titles.VideoLine(video, inChannel: true, today);
        Facts = Words.Join(Line, video.PositionMs is > 0 and var position ? TimeText.Left(Math.Max(0, (video.DurationMs ?? 0) - position)) : null);
        FormatParts = MediaText.FormatParts(file);
        ChannelTitle = video.ChannelTitle ?? "";
        Overview = video.Overview;
        Artwork = video.PosterUrl;
        SourceUri = Uri.TryCreate(video.SourceUrl, UriKind.Absolute, out var source) ? source : null;
        Details = Rows(video, file, today);
        Quality = video.Height is > 0 and var height ? $"{height}p" : null;
        WatchStep = YouTubeCards.Step(video);
        IsFavorite = starred;
        PlayLabel = video.PositionMs > 0 ? "Resume" : "Play";
        Next = next is { } n ? YouTubeCards.Video(n, inChannel: true, today) : null;
        Previous = previous is { } p ? YouTubeCards.Video(p, inChannel: true, today) : null;
        MoreTitle = $"More from {ChannelTitle}";
        MoreFromChannel.Patch(others.Select(v => YouTubeCards.Video(v, inChannel: true, today)).ToList(), c => c.Key);
        shown = new HashSet<Guid>([id, .. new[] { next, previous }.Concat(others).Select(v => v?.Id).OfType<Guid>()]);
        _ = PlayabilityAsync();
    }

    private List<DetailRow> Rows(YouTubeVideo video, MediaFile? file, DateOnly today)
    {
        var tracks = file?.Tracks ?? [];
        var added = video.AddedAt is { } at ? TimeText.Added(TimeZoneInfo.ConvertTime(at, signedIn.Time.LocalTimeZone), today) : "";
        return
        [
            .. new[]
            {
                new DetailRow("Chapters", file?.Chapters is { Count: > 0 } chapters ? chapters.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""),
                new DetailRow("Subtitles", MediaText.SubtitleLine(tracks)),
                new DetailRow("Video", MediaText.VideoLine(tracks.FirstOrDefault(t => t.Kind == TrackKind.Video), file?.Bitrate)),
                new DetailRow("Added", added),
            }.Where(r => r.Value.Length > 0),
        ];
    }

    /// <summary>Asks the server how this device plays the video, once, while it answers; the line stays empty otherwise.</summary>
    private async Task PlayabilityAsync()
    {
        if (snapshot is not { } device || verdict is not null || asking || !signedIn.Plays(id)) return;
        asking = true;
        try
        {
            verdict = await PlayabilityCheck.AskAsync(signedIn, id, device);
        }
        finally
        {
            asking = false;
        }
        PlayabilityLine = MediaText.Playability(verdict);
        PlayabilityDirect = verdict == Verdict.Direct_play;
    }
}
