using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.YouTube;

/// <summary>
/// A video's page: Play (Resume), the watched toggle, the channel's link, the videos just after
/// and before it, and more from its channel. No route opens it yet: see YouTubeCards.Video.
/// </summary>
public sealed partial class VideoViewModel : ScreenViewModel
{
    private const int MoreCount = 12;

    private readonly SignedIn signedIn;
    private readonly Guid id;
    private Guid? channelId;
    private Guid? libraryId;
    private HashSet<Guid> shown = [];

    public VideoViewModel(SignedIn signedIn, Guid videoId)
    {
        this.signedIn = signedIn;
        id = videoId;
        Adds = AddTarget.ByRoute(new VideoRoute(videoId))!;
        FollowLive(signedIn.Live, EventKind.Library, e => e.LibraryId is null || e.LibraryId == libraryId);
        FollowLive(signedIn.Live, EventKind.Watch_state, e => e.ItemId is { } item && shown.Contains(item));
    }

    public Guid VideoId => id;

    /// <summary>What Add to playlist and Add to station add: the video.</summary>
    public AddTarget Adds { get; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>"12m 5s · 3 days ago".</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = "";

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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatchLabel))]
    public partial int WatchStep { get; private set; }

    public string WatchLabel => WatchSteps.ButtonLabel(WatchStep);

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
    [RelayCommand]
    private void Play() => signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(id)));

    [RelayCommand]
    private void OpenChannel()
    {
        if (channelId is { } channel) signedIn.Navigator.Go(new ChannelRoute(channel));
    }

    [RelayCommand]
    private void Open(Card card) => signedIn.Navigator.Go(card.Route);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleWatchedAsync()
    {
        try
        {
            await signedIn.Api.Profiles[signedIn.ProfileId].WatchState[id].PutAsync(new WatchStateInput { Watched = WatchSteps.Toggled(WatchStep) });
        }
        catch (Exception e)
        {
            Alert = Describe(e);
            return;
        }
        Alert = null;
        signedIn.Live.Hold(EventKind.Watch_state, id);
        await ReloadAsync();
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var api = signedIn.Api.Youtube.Videos;
        var video = await api[id].GetAsync(cancellationToken: cancel) ?? throw new InvalidOperationException("The server sent no video.");
        var related = api[id].Related.GetAsync(cancellationToken: cancel);
        var more = api.GetAsync(q => (q.QueryParameters.ChannelId, q.QueryParameters.Limit) = (video.ChannelId, MoreCount + 1), cancel);
        await Task.WhenAll(related, more);
        var today = YouTubeCards.Today(signedIn.Time);
        var around = await related;
        var others = ((await more)?.Items ?? []).Where(v => v.Id != id).Take(MoreCount).ToList();
        (channelId, libraryId) = (video.ChannelId, video.LibraryId);
        Title = video.Title ?? "";
        Line = Titles.VideoLine(video, inChannel: true, today);
        ChannelTitle = video.ChannelTitle ?? "";
        Overview = video.Overview;
        Artwork = video.PosterUrl;
        Quality = video.Height is > 0 and var height ? $"{height}p" : null;
        WatchStep = YouTubeCards.Step(video);
        PlayLabel = video.PositionMs > 0 ? "Resume" : "Play";
        Next = around?.Next is { } next ? YouTubeCards.Video(next, inChannel: true, today) : null;
        Previous = around?.Previous is { } previous ? YouTubeCards.Video(previous, inChannel: true, today) : null;
        MoreTitle = $"More from {ChannelTitle}";
        MoreFromChannel.Patch(others.Select(v => YouTubeCards.Video(v, inChannel: true, today)).ToList(), c => c.Key);
        shown = [id, .. new[] { around?.Next, around?.Previous }.Concat(others).Select(v => v?.Id).OfType<Guid>()];
    }
}
