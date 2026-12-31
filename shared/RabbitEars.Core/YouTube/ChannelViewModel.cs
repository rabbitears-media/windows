using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Music;
using RabbitEars.Core.Session;
using VideoOrder = RabbitEars.Api.Youtube.Videos.GetOrderQueryParameterType;

namespace RabbitEars.Core.YouTube;

/// <summary>
/// A channel: its counts, Play (Resume) of the video in progress else the newest, Shuffle of every
/// video, the watched toggle for every video, and the videos in the order picked here.
/// </summary>
public sealed partial class ChannelViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private readonly Guid id;

    /// <summary>The videos the list has read, for Shuffle and for the watch changes that move them.</summary>
    private readonly Dictionary<Guid, YouTubeVideo> videos = [];

    private YouTubeVideo? play;
    private Guid? libraryId;
    private string? listed;

    public ChannelViewModel(SignedIn signedIn, ChannelRoute route)
    {
        this.signedIn = signedIn;
        id = route.ChannelId;
        Adds = AddTarget.ByRoute(route)!;
        VideoSort = new(signedIn, null,
        [
            new("Newest", YouTubeVideoSort.Newest, false), new("Oldest", YouTubeVideoSort.Oldest, true),
            new("Title", YouTubeVideoSort.Title, true), new("Length", YouTubeVideoSort.Length, false),
            new("Recently played", YouTubeVideoSort.Played, false),
        ]);
        VideoSort.Changed += Changed;
        FollowLive(signedIn.Live, EventKind.Library, e => e.LibraryId is null || e.LibraryId == libraryId);
        FollowLive(signedIn.Live, EventKind.Watch_state, e =>
            (YouTubeVideoSort)VideoSort.Chosen.Value == YouTubeVideoSort.Played || (e.ItemId is { } item && (videos.ContainsKey(item) || item == play?.Id)));
    }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>"212 videos · 3 unwatched · Last video yesterday".</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = "";

    [ObservableProperty]
    public partial string? Overview { get; private set; }

    [ObservableProperty]
    public partial string? Artwork { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatchLabel))]
    public partial int WatchStep { get; private set; }

    /// <summary>"Mark as Watched", or "Mark as Unwatched" once every video is watched.</summary>
    public string WatchLabel => WatchSteps.ButtonLabel(WatchStep);

    /// <summary>"Resume" when Play continues a video, else "Play".</summary>
    [ObservableProperty]
    public partial string PlayLabel { get; private set; } = "Play";

    [ObservableProperty]
    public partial bool CanPlay { get; private set; }

    /// <summary>The video Play plays, which a Watch Together here plays too; null without one.</summary>
    [ObservableProperty]
    public partial Guid? PlayItemId { get; private set; }

    /// <summary>What Add to playlist and Add to station add: the channel.</summary>
    public AddTarget Adds { get; }

    /// <summary>Why the watched toggle failed, as a person reads it; null once it succeeds.</summary>
    [ObservableProperty]
    public partial string? Alert { get; private set; }

    /// <summary>Each card plays its video.</summary>
    public PagedList<Card> Videos { get; } = new(c => c.Key);

    /// <summary>The order of Videos, which this screen alone keeps.</summary>
    public ListSort VideoSort { get; }

    [RelayCommand]
    private void Play()
    {
        if (play?.Id is { } video) signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(video)));
    }

    /// <summary>Every video the server has a file for, once each in an order fixed now, each from its start.</summary>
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
        var ids = Videos.Items.Select(c => Guid.Parse(c.Key)).Where(v => videos[v].Unavailable != true).ToArray();
        Random.Shared.Shuffle(ids);
        if (ids.Length > 0) signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(ids[0]) { PositionMs = 0, Queue = ids[1..] }));
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleWatchedAsync()
    {
        var watched = WatchSteps.Toggled(WatchStep);
        try
        {
            await signedIn.Api.Profiles[signedIn.ProfileId].Youtube.Channels[id].WatchState.PutAsync(new YouTubeChannelWatchInput { Watched = watched });
        }
        catch (Exception e)
        {
            Alert = Describe(e);
            return;
        }
        Alert = null;
        // Each video's mark comes back as its own event: the reload below shows them all at once.
        var shown = play?.Id is { } next ? videos.Keys.Append(next) : videos.Keys;
        foreach (var video in shown.Distinct()) signedIn.Live.Hold(EventKind.Watch_state, video);
        await ReloadAsync();
    }

    [RelayCommand]
    private void Open(Card card) => signedIn.Navigator.Go(card.Route);

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var api = signedIn.Api.Youtube;
        var channel = api.Channels[id].GetAsync(cancellationToken: cancel);
        var resume = api.Videos.GetAsync(q =>
        {
            (q.QueryParameters.ChannelId, q.QueryParameters.InProgress) = (id, true);
            (q.QueryParameters.Sort, q.QueryParameters.Limit) = (YouTubeVideoSort.Newest, 1);
        }, cancel);
        var newest = api.Videos.GetAsync(q => (q.QueryParameters.ChannelId, q.QueryParameters.Sort, q.QueryParameters.Limit) = (id, YouTubeVideoSort.Newest, 1), cancel);
        var query = VideoSort.Identity;
        var list = query == listed ? Videos.RefreshAsync(cancel) : Videos.StartAsync(VideoListing(), cancel);
        await Task.WhenAll(channel, resume, newest, list);
        listed = query;
        var shown = await channel ?? throw new InvalidOperationException("The server sent no channel.");
        libraryId = shown.LibraryId;
        Title = shown.Title ?? "";
        Line = YouTubeCards.ChannelLine(shown, YouTubeCards.Today(signedIn.Time));
        Overview = shown.Overview;
        Artwork = shown.PosterUrl;
        WatchStep = YouTubeCards.Step(shown);
        play = (await resume)?.Items?.FirstOrDefault() ?? (await newest)?.Items?.FirstOrDefault();
        PlayLabel = play?.PositionMs > 0 ? "Resume" : "Play";
        CanPlay = play is not null;
        PlayItemId = play?.Id;
    }

    private Func<int, CancellationToken, Task<ListPage<Card>>> VideoListing()
    {
        var (sort, order) = ((YouTubeVideoSort)VideoSort.Chosen.Value, VideoSort.Order(VideoOrder.Asc, VideoOrder.Desc));
        var today = YouTubeCards.Today(signedIn.Time);
        return async (offset, cancel) =>
        {
            var page = await signedIn.Api.Youtube.Videos.GetAsync(q =>
            {
                (q.QueryParameters.ChannelId, q.QueryParameters.Limit, q.QueryParameters.Offset) = (id, MusicViewModel.PageSize, offset);
                (q.QueryParameters.Sort, q.QueryParameters.Order) = (sort, order);
            }, cancel);
            var items = page?.Items ?? [];
            foreach (var video in items) videos[video.Id!.Value] = video;
            return new([.. items.Select(v => YouTubeCards.Video(v, inChannel: true, today))], page?.NextOffset);
        };
    }
}
