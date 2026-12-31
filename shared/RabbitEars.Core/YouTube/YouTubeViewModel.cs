using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Music;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using ChannelOrder = RabbitEars.Api.Youtube.Channels.GetOrderQueryParameterType;
using VideoOrder = RabbitEars.Api.Youtube.Videos.GetOrderQueryParameterType;

namespace RabbitEars.Core.YouTube;

public enum YouTubeTab { Videos, Channels }

/// <summary>
/// YouTube: the Videos tab pages in every video, with its sort and filters; the Channels tab lists
/// every channel, which the Channel pick and the count read whichever tab shows. The tab and each
/// sort are kept on this device.
/// </summary>
public sealed partial class YouTubeViewModel : ScreenViewModel
{
    private const int PageSize = MusicViewModel.PageSize;
    private const string TabKey = "tab.youtube";

    private readonly SignedIn signedIn;
    private readonly ProfileValues values;
    private List<YouTubeChannel> channels = [];
    private string? listedVideos;

    public YouTubeViewModel(SignedIn signedIn, YouTubeRoute route)
    {
        _ = route;
        this.signedIn = signedIn;
        values = new ProfileValues(signedIn);
        VideoSort = new(signedIn, "videos",
        [
            new("Newest", YouTubeVideoSort.Newest, false), new("Title", YouTubeVideoSort.Title, true),
            new("Channel", YouTubeVideoSort.Channel, true), new("Length", YouTubeVideoSort.Length, false),
            new("Recently played", YouTubeVideoSort.Played, false),
        ]);
        ChannelSort = new(signedIn, "channels", [new("Title", YouTubeChannelSort.Title, true), new("Latest video", YouTubeChannelSort.Latest, false)]);
        VideoFilters = new(true, signedIn.Features.Has(ServerFeatures.FavoritesFilter), "Channel");
        ChannelFilters = new(true, false, null);
        VideoSort.Changed += Changed;
        ChannelSort.Changed += Changed;
        VideoFilters.Changed += Changed;
        // Unwatched among channels is the list's own, read again from what is held.
        ChannelFilters.Changed += ShowChannels;
        Videos.PropertyChanged += (_, _) => ShowCaption();
        Tab = Enum.TryParse<YouTubeTab>(values.Get(TabKey), out var tab) ? tab : YouTubeTab.Videos;
        FollowLive(signedIn.Live, EventKind.Library, _ => true);
        FollowLive(signedIn.Live, EventKind.Watch_state, Shows);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Sort), nameof(Filters))]
    public partial YouTubeTab Tab { get; set; }

    /// <summary>Each card plays its video.</summary>
    public PagedList<Card> Videos { get; } = new(c => c.Key);

    public ObservableCollection<Card> Channels { get; } = [];

    public ListSort VideoSort { get; }

    public ListSort ChannelSort { get; }

    public ListFilters VideoFilters { get; }

    public ListFilters ChannelFilters { get; }

    public ListSort Sort => Tab == YouTubeTab.Videos ? VideoSort : ChannelSort;

    public ListFilters Filters => Tab == YouTubeTab.Videos ? VideoFilters : ChannelFilters;

    /// <summary>"1,210 videos", "38 of 1,210 videos" while a filter is on, "12 channels"; "" until the list arrives.</summary>
    [ObservableProperty]
    public partial string Caption { get; private set; } = "";

    [RelayCommand]
    private void Open(Card card) => signedIn.Navigator.Go(card.Route);

    partial void OnTabChanged(YouTubeTab value)
    {
        values.Set(TabKey, value.ToString());
        Changed();
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var (sort, order) = ((YouTubeChannelSort)ChannelSort.Chosen.Value, ChannelSort.Order(ChannelOrder.Asc, ChannelOrder.Desc));
        channels = await Pages.AllAsync(async offset =>
        {
            var page = await signedIn.Api.Youtube.Channels.GetAsync(q =>
            {
                (q.QueryParameters.Limit, q.QueryParameters.Offset) = (PageSize, offset);
                (q.QueryParameters.Sort, q.QueryParameters.Order) = (sort, order);
            }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        VideoFilters.Offer(channels.OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase).Select(c => new ListChoice(c.Id, c.Title ?? "")));
        if (Tab == YouTubeTab.Videos)
        {
            var query = VideoSort.Identity + VideoFilters.Identity;
            await (query == listedVideos ? Videos.RefreshAsync(cancel) : Videos.StartAsync(VideoListing(), cancel));
            listedVideos = query;
        }
        ShowChannels();
    }

    private Func<int, CancellationToken, Task<ListPage<Card>>> VideoListing()
    {
        var (sort, order) = ((YouTubeVideoSort)VideoSort.Chosen.Value, VideoSort.Order(VideoOrder.Asc, VideoOrder.Desc));
        var (unwatched, favorite, channel) = (VideoFilters.Unwatched ? true : (bool?)null, VideoFilters.Favorites ? true : (bool?)null, VideoFilters.Picked.Id);
        var today = YouTubeCards.Today(signedIn.Time);
        return async (offset, cancel) =>
        {
            var page = await signedIn.Api.Youtube.Videos.GetAsync(q =>
            {
                (q.QueryParameters.Limit, q.QueryParameters.Offset) = (PageSize, offset);
                (q.QueryParameters.Sort, q.QueryParameters.Order) = (sort, order);
                (q.QueryParameters.Unwatched, q.QueryParameters.Favorite, q.QueryParameters.ChannelId) = (unwatched, favorite, channel);
            }, cancel);
            return new([.. (page?.Items ?? []).Select(v => YouTubeCards.Video(v, inChannel: false, today))], page?.NextOffset);
        };
    }

    private void ShowChannels()
    {
        var shown = channels.Where(c => !ChannelFilters.Unwatched || c.UnwatchedCount > 0).ToList();
        Channels.Patch(shown.Select(YouTubeCards.Channel).ToList(), c => c.Key);
        ShowCaption();
    }

    /// <summary>Every video is the sum of the channels' counts, as no video page counts the whole listing.</summary>
    private void ShowCaption() => Caption = Tab == YouTubeTab.Channels
        ? MusicText.Count(Channels.Count, channels.Count, "channel", ChannelFilters.IsOn)
        : listedVideos is null ? "" : MusicText.Count(Videos.Count, channels.Sum(c => c.VideoCount ?? 0), "video", VideoFilters.IsOn, Videos.HasMore);

    /// <summary>Whether a watch change moves what shows: a channel's counts, a video listed, or a list ordered or filtered by watching.</summary>
    private bool Shows(Event e) =>
        Tab == YouTubeTab.Channels
        || VideoFilters.Unwatched
        || (YouTubeVideoSort)VideoSort.Chosen.Value == YouTubeVideoSort.Played
        || Videos.Items.Any(c => c.Key == e.ItemId?.ToString());
}
