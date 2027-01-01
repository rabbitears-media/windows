using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Music;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.YouTube;

/// <summary>
/// A channel: its counts, Play (Resume) of the video in progress else the newest, Shuffle of every
/// video, the watched toggle for every video, and the videos in the order picked here, all read
/// from the replica. A library change reloads; a watch change names a video of the channel, or
/// under the Recently played order reloads at most once a minute.
/// </summary>
public sealed partial class ChannelViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private readonly Guid id;

    /// <summary>The videos the list has read, for Shuffle.</summary>
    private readonly Dictionary<Guid, YouTubeVideo> videos = [];

    private readonly Pace pace;
    private YouTubeVideo? play;
    private IReadOnlySet<Guid> channelVideos = new HashSet<Guid>();
    private string? listed;

    public ChannelViewModel(SignedIn signedIn, ChannelRoute route)
    {
        this.signedIn = signedIn;
        id = route.ChannelId;
        Adds = AddTarget.ByRoute(route)!;
        pace = new(signedIn.Time, Changed);
        VideoSort = new(signedIn, null,
        [
            new("Newest", YouTubeVideoSort.Newest), new("Oldest", YouTubeVideoSort.Oldest),
            new("Title", YouTubeVideoSort.Title), new("Channel", YouTubeVideoSort.Channel),
            new("Length", YouTubeVideoSort.Length), new("Recently played", YouTubeVideoSort.Played),
        ]);
        VideoSort.Changed += Changed;
        Videos.PropertyChanged += (_, _) => OnPropertyChanged(nameof(CanShuffle));
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Library);
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Favorites, c => c.Ids?.Contains(id) != false);
        Follow(signedIn.Sync.Replica.OnChange(Watched));
        Follow(signedIn.OnReach(PlaysChanged));
    }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>"212 videos · 3 unwatched · Last video yesterday".</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = "";

    /// <summary>The parts of <see cref="Line"/>, each its own text.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Facts { get; private set; } = [];

    [ObservableProperty]
    public partial string? Overview { get; private set; }

    [ObservableProperty]
    public partial string? Artwork { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatchLabel))]
    public partial int WatchStep { get; private set; }

    /// <summary>"Mark as Watched", or "Mark as Unwatched" once every video is watched.</summary>
    public string WatchLabel => WatchSteps.ButtonLabel(WatchStep);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteLabel))]
    public partial bool IsFavorite { get; private set; }

    public string FavoriteLabel => IsFavorite ? "Unfavorite" : "Favorite";

    /// <summary>"Resume" when Play continues a video, else "Play".</summary>
    [ObservableProperty]
    public partial string PlayLabel { get; private set; } = "Play";

    [ObservableProperty]
    public partial bool CanPlay { get; private set; }

    /// <summary>The video Play plays, which a Watch Together here plays too; null without one.</summary>
    [ObservableProperty]
    public partial Guid? PlayItemId { get; private set; }

    /// <summary>Play can start now: off while what it plays needs a server that doesn't answer.</summary>
    public bool PlaysNow => PlayItemId is not { } video || signedIn.Plays(video);

    /// <summary>Shuffle has something to play: a listed video the server has a file for, or pages not yet read.</summary>
    public bool CanShuffle => Videos.HasMore || Videos.Items.Any(c => videos.TryGetValue(Guid.Parse(c.Key), out var video) && video.Unavailable != true && signedIn.Plays(video.Id!.Value));

    partial void OnPlayItemIdChanged(Guid? value) => PlaysChanged();

    private void PlaysChanged()
    {
        OnPropertyChanged(nameof(PlaysNow));
        OnPropertyChanged(nameof(CanShuffle));
        PlayCommand.NotifyCanExecuteChanged();
    }

    /// <summary>What Add to playlist and Add to station add: the channel.</summary>
    public AddTarget Adds { get; }

    public Guid ChannelId => id;

    /// <summary>Why the watched toggle failed, as a person reads it; null once it succeeds.</summary>
    [ObservableProperty]
    public partial string? Alert { get; private set; }

    /// <summary>Each card plays its video.</summary>
    public PagedList<Card> Videos { get; } = new(c => c.Key);

    /// <summary>The order of Videos, which this screen alone keeps.</summary>
    public ListSort VideoSort { get; }

    [RelayCommand(CanExecute = nameof(PlaysNow))]
    private void Play()
    {
        if (play?.Id is { } video && PlaysNow) signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(video)));
    }

    /// <summary>Every video the server has a file for, once each in an order fixed now, each from its start; offline, only those on the device.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ShuffleAsync()
    {
        try
        {
            await Videos.LoadAllAsync(CancellationToken.None);
        }
        catch (Exception e)
        {
            Alert = Describe(e);
            return;
        }
        var ids = Videos.Items.Select(c => Guid.Parse(c.Key)).Where(v => videos[v].Unavailable != true && signedIn.Plays(v)).ToArray();
        Random.Shared.Shuffle(ids);
        if (ids.Length > 0) signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(ids[0]) { PositionMs = 0, Queue = ids[1..] }));
    }

    /// <summary>Queues the mark: the replica takes it at once, which reloads the page.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleWatchedAsync()
    {
        try
        {
            await signedIn.Sync.Queue.PutChannelWatchStateAsync(WatchSteps.Toggled(WatchStep), id, signedIn.ProfileId);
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

    [RelayCommand]
    private void Open(Card card) => signedIn.Navigator.Go(card.Route);

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var (replica, profile) = (signedIn.Sync.Replica, signedIn.ProfileId);
        var (shown, ids, target, starred) = await replica.ReadAsync(db =>
        {
            var found = YouTubeRows.Channels(db, profile, id: id).FirstOrDefault();
            var next = YouTubeRows.Play(db, profile, id) is { } video ? YouTubeRows.Videos(db, profile, new() { Id = video }).Rows.FirstOrDefault() : null;
            return (found, YouTubeRows.VideoIds(db, id).ToHashSet(), next, CatalogRows.IsFavorite(db, profile, id));
        });
        if (shown is null) throw new ApiFailure(404, "not_found", "This channel isn’t in the library.");
        var query = VideoSort.Identity;
        await (query == listed ? Videos.RefreshAsync(cancel) : Videos.StartAsync(VideoListing(), cancel));
        listed = query;
        channelVideos = ids;
        Title = shown.Title ?? "";
        var today = YouTubeCards.Today(signedIn.Time);
        Line = YouTubeCards.ChannelLine(shown, today);
        Facts = YouTubeCards.ChannelFacts(shown, today);
        Overview = shown.Overview;
        Artwork = shown.PosterUrl;
        WatchStep = YouTubeCards.Step(shown);
        IsFavorite = starred;
        play = target;
        PlayLabel = play?.PositionMs > 0 ? "Resume" : "Play";
        CanPlay = play is not null;
        PlayItemId = play?.Id;
        pace.Read();
    }

    private Func<int, CancellationToken, Task<ListPage<Card>>> VideoListing() =>
        YouTubeCards.VideoListing(signedIn, new VideoFilter
        {
            ChannelId = id,
            Sort = (YouTubeVideoSort)VideoSort.Chosen.Value,
            Reversed = VideoSort.Reversed,
            Limit = MusicViewModel.PageSize,
        }, inChannel: true, seen: page =>
        {
            foreach (var video in page) videos[video.Id!.Value] = video;
        });

    /// <summary>A watch change to a video of the channel reloads, or under the Recently played order at most once a minute while shown.</summary>
    private void Watched(ReplicaChange c)
    {
        if (c.Group != ReplicaGroup.Watched) return;
        if ((YouTubeVideoSort)VideoSort.Chosen.Value == YouTubeVideoSort.Played)
        {
            if (IsShown && c.Ids is not null) _ = pace.CallAsync();
            else Changed();
        }
        else if (c.Ids is not { } ids || channelVideos.Overlaps(ids)) Changed();
    }
}
