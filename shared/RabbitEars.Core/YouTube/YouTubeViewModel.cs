using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.YouTube;

public enum YouTubeTab { Videos, Channels }

/// <summary>
/// YouTube, read from the replica: the Videos tab pages in every video, with its sort and filters;
/// the Channels tab lists every channel, which the Channel pick reads whichever tab shows. The tab
/// and each sort are kept on this device. A library change reloads; a watch change reloads a list
/// that watching orders, filters or counts at most once a minute, else only when it names a video
/// listed.
/// </summary>
public sealed partial class YouTubeViewModel : ScreenViewModel
{
    private const int PageSize = MusicViewModel.PageSize;
    private const string TabKey = "tab.youtube";

    private readonly SignedIn signedIn;
    private readonly ProfileValues values;
    private readonly Pace pace;
    private List<YouTubeChannel> channels = [];
    private int videoTotal;
    private string? listedVideos;

    public YouTubeViewModel(SignedIn signedIn, YouTubeRoute route)
    {
        _ = route;
        this.signedIn = signedIn;
        values = new ProfileValues(signedIn);
        Selection = new(signedIn);
        pace = new(signedIn.Time, Changed);
        VideoSort = new(signedIn, "videos",
        [
            new("Newest", YouTubeVideoSort.Newest), new("Title", YouTubeVideoSort.Title),
            new("Channel", YouTubeVideoSort.Channel), new("Length", YouTubeVideoSort.Length),
            new("Recently played", YouTubeVideoSort.Played),
        ]);
        ChannelSort = new(signedIn, "channels", [new("Title", YouTubeChannelSort.Title), new("Latest video", YouTubeChannelSort.Latest)]);
        VideoFilters = new(signedIn, "videos", true, true, "Channel", offersDownloaded: true);
        if (signedIn.Downloads is { } downloads)
            Follow(downloads.OnFilterChanged(() =>
            {
                VideoFilters.DownloadsMoved();
                Changed();
            }));
        ChannelFilters = new(signedIn, "channels", true, false, null);
        VideoSort.Changed += Changed;
        ChannelSort.Changed += Changed;
        VideoFilters.Changed += Changed;
        // Unwatched among channels is the list's own, read again from what is held.
        ChannelFilters.Changed += ShowChannels;
        Videos.PropertyChanged += (_, _) => ShowCaption();
        Tab = Enum.TryParse<YouTubeTab>(values.Get(TabKey), out var tab) ? tab : YouTubeTab.Videos;
        UseSelection();
        Views = new KindViews(signedIn, PlaylistKind.Youtube, false);
        Views.PropertyChanged += (sender, e) =>
        {
            if (e.PropertyName == nameof(KindViews.Current) && Views.Current is not null) Selection.End();
        };
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Library);
        Follow(signedIn.Sync.Replica.OnChange(Watched));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Sort), nameof(Filters))]
    public partial YouTubeTab Tab { get; set; }

    /// <summary>The Playlists and Stations views beside the tabs.</summary>
    public KindViews Views { get; }

    public override Task AppearAsync() => Task.WhenAll(base.AppearAsync(), Views.AppearAsync());

    public override void Disappear()
    {
        Selection.End();
        base.Disappear();
        Views.Disappear();
    }

    public override void Dispose()
    {
        Views.Dispose();
        base.Dispose();
    }

    /// <summary>Each card plays its video.</summary>
    public PagedList<Card> Videos { get; } = new(c => c.Key);

    public ObservableCollection<Card> Channels { get; } = [];

    /// <summary>The picks of the tab's list; each tab selects its own kind.</summary>
    public LibrarySelection Selection { get; }

    public ListSort VideoSort { get; }

    public ListSort ChannelSort { get; }

    public ListFilters VideoFilters { get; }

    public ListFilters ChannelFilters { get; }

    public ListSort Sort => Tab == YouTubeTab.Videos ? VideoSort : ChannelSort;

    public ListFilters Filters => Tab == YouTubeTab.Videos ? VideoFilters : ChannelFilters;

    /// <summary>"1,210 videos", "38 of 1,210 videos" while a filter is on, "12 channels"; "" until the list arrives.</summary>
    [ObservableProperty]
    public partial string Caption { get; private set; } = "";

    /// <summary>The count as Caption says it, though an empty Downloaded list says its note in Caption.</summary>
    [ObservableProperty]
    public partial string CountText { get; private set; } = "";

    /// <summary>"No videos match." (or "Nothing downloaded here yet.") for an empty Videos list; "" otherwise.</summary>
    [ObservableProperty]
    public partial string EmptyText { get; private set; } = "";

    [RelayCommand]
    private void Open(Card card) => signedIn.Navigator.Go(card.Route);

    partial void OnTabChanged(YouTubeTab value)
    {
        values.Set(TabKey, value.ToString());
        UseSelection();
        Changed();
    }

    private void UseSelection() => Selection.Use(
        Tab == YouTubeTab.Videos ? SelectKind.Video : SelectKind.Channel,
        Tab == YouTubeTab.Videos
            ? SelectionSource.Of(Videos, SelectionSource.Id)
            : SelectionSource.Held(() => [.. Channels.Select(SelectionSource.Id)]));

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var (replica, profile) = (signedIn.Sync.Replica, signedIn.ProfileId);
        var (sort, reversed) = ((YouTubeChannelSort)ChannelSort.Chosen.Value, ChannelSort.Reversed);
        (channels, videoTotal) = await replica.ReadAsync(db => (YouTubeRows.Channels(db, profile, sort, reversed), YouTubeRows.CountVideos(db, profile, new())));
        VideoFilters.Offer(channels.OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase).Select(c => new ListChoice(c.Id, c.Title ?? "")));
        if (Tab == YouTubeTab.Videos)
        {
            var query = VideoSort.Identity + VideoFilters.Identity;
            await (query == listedVideos ? Videos.RefreshAsync(cancel) : Videos.StartAsync(VideoListing(), cancel));
            listedVideos = query;
        }
        ShowChannels();
        pace.Read();
    }

    private Func<int, CancellationToken, Task<ListPage<Card>>> VideoListing() =>
        YouTubeCards.VideoListing(signedIn, new VideoFilter
        {
            Sort = (YouTubeVideoSort)VideoSort.Chosen.Value,
            Reversed = VideoSort.Reversed,
            Unwatched = VideoFilters.Unwatched,
            Favorites = VideoFilters.Favorites,
            ChannelId = VideoFilters.Picked.Id,
            Only = VideoFilters.Only,
            Limit = PageSize,
        }, inChannel: false);

    private void ShowChannels()
    {
        var shown = channels.Where(c => !ChannelFilters.Unwatched || c.UnwatchedCount > 0).ToList();
        Channels.Patch(shown.Select(YouTubeCards.Channel).ToList(), c => c.Key);
        ShowCaption();
    }

    private void ShowCaption()
    {
        var none = Tab == YouTubeTab.Videos && listedVideos is not null && Videos.Count == 0;
        CountText = Tab == YouTubeTab.Channels
            ? MusicText.Count(Channels.Count, channels.Count, "channel", ChannelFilters.IsOn)
            : listedVideos is null ? "" : MusicText.Count(Videos.Count, videoTotal, "video", VideoFilters.IsOn);
        EmptyText = none ? VideoFilters.DownloadedEmpty ?? "No videos match." : "";
        Caption = none && VideoFilters.DownloadedEmpty is { } nothing ? nothing : CountText;
    }

    /// <summary>
    /// A watch change moves a list that watching orders, filters or counts (the Channels tab, the
    /// Unwatched filter, the Recently played sort) at most once a minute while shown, else when it
    /// is next shown; any other list moves only for a video it lists.
    /// </summary>
    private void Watched(ReplicaChange c)
    {
        if (c.Group != ReplicaGroup.Watched) return;
        var aggregate = Tab == YouTubeTab.Channels || VideoFilters.Unwatched || (YouTubeVideoSort)VideoSort.Chosen.Value == YouTubeVideoSort.Played;
        if (aggregate)
        {
            if (IsShown && c.Ids is not null) _ = pace.CallAsync();
            else Changed();
        }
        else if (c.Ids is not { } ids || Videos.Items.Any(v => ids.Contains(Guid.Parse(v.Key)))) Changed();
    }
}
