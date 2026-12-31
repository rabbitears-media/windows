using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using AlbumOrder = RabbitEars.Api.Music.Albums.GetOrderQueryParameterType;
using SongOrder = RabbitEars.Api.Music.Songs.GetOrderQueryParameterType;

namespace RabbitEars.Core.Music;

public enum MusicTab { Albums, Artists, Songs }

/// <summary>
/// Music: Recently played above the tab's list (Albums, Artists or Songs), each with its own sort
/// and filters. The tab and each sort are kept on this device; a library scan reloads what shows.
/// </summary>
public sealed partial class MusicViewModel : ScreenViewModel
{
    internal const int PageSize = 200;
    private const int RecentLimit = 20;
    private const string TabKey = "tab.music";

    private readonly SignedIn signedIn;
    private readonly ProfileValues values;
    private readonly MusicPlayer player;

    /// <summary>The songs the Songs tab has read, for the queue its Play makes.</summary>
    private readonly Dictionary<Guid, MusicSong> songs = [];

    /// <summary>Each tab's listing on screen, as its sort and filters name it.</summary>
    private readonly Dictionary<MusicTab, string> listed = [];

    /// <summary>Each tab's rows before any filter, for the caption's "of 1,210".</summary>
    private readonly Dictionary<MusicTab, int> totals = [];

    private bool genresRead;
    private Guid? heardAlbum;

    public MusicViewModel(SignedIn signedIn, MusicRoute route, MusicPlayer player)
    {
        _ = route;
        this.signedIn = signedIn;
        values = new ProfileValues(signedIn);
        this.player = player;
        var favorites = signedIn.Features.Has(ServerFeatures.FavoritesFilter);
        AlbumSort = new(signedIn, "albums",
        [
            new("Recently added", MusicAlbumSort.Added, false), new("Title", MusicAlbumSort.Title, true),
            new("Artist", MusicAlbumSort.Artist, true), new("Year", MusicAlbumSort.Year, false),
        ]);
        SongSort = new(signedIn, "songs",
        [
            new("Title", MusicSongSort.Title, true), new("Artist", MusicSongSort.Artist, true),
            new("Album", MusicSongSort.Album, true), new("Recently added", MusicSongSort.Added, false),
        ]);
        AlbumFilters = new(false, favorites, "Genre");
        ArtistFilters = new(false, false, "Genre");
        SongFilters = new(false, favorites, "Genre");
        foreach (var sort in new[] { AlbumSort, SongSort }) sort.Changed += Changed;
        foreach (var filters in new[] { AlbumFilters, ArtistFilters, SongFilters }) filters.Changed += Changed;
        Tab = Enum.TryParse<MusicTab>(values.Get(TabKey), out var tab) ? tab : MusicTab.Albums;
        heardAlbum = player.AlbumId;
        FollowLive(signedIn.Live, EventKind.Library, _ => true);
        Follow(player.OnSongChanged(SongChanged));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Sort), nameof(Filters))]
    public partial MusicTab Tab { get; set; }

    /// <summary>Albums and music playlists the profile played last, newest first.</summary>
    public ObservableCollection<Card> Recent { get; } = [];

    public PagedList<Card> Albums { get; } = new(c => c.Key);

    public PagedList<Card> Artists { get; } = new(c => c.Key);

    /// <summary>Each row's Detail is "Artist · Album".</summary>
    public PagedList<SongRow> Songs { get; } = new(r => r.Key);

    public ListSort AlbumSort { get; }

    public ListSort SongSort { get; }

    public ListFilters AlbumFilters { get; }

    public ListFilters ArtistFilters { get; }

    public ListFilters SongFilters { get; }

    /// <summary>The tab's sort; Artists has none, always A to Z.</summary>
    public ListSort? Sort => Tab switch
    {
        MusicTab.Albums => AlbumSort,
        MusicTab.Songs => SongSort,
        _ => null,
    };

    public ListFilters Filters => FiltersOf(Tab);

    /// <summary>"1,210 albums", or "38 of 1,210 albums" while a filter is on; "" until the tab's list arrives.</summary>
    [ObservableProperty]
    public partial string Caption { get; private set; } = "";

    [RelayCommand]
    private void Open(Card card) => signedIn.Navigator.Go(card.Route);

    /// <summary>Plays the Songs tab from the row, the whole list its queue: the pages not read yet are read first.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task PlaySongAsync(SongRow row)
    {
        try
        {
            await Songs.LoadAllAsync(CancellationToken.None);
        }
        catch (Exception e)
        {
            player.Tell(Describe(e));
            return;
        }
        var queue = Songs.Items.Select(r => songs[r.Id]).ToList();
        await player.PlayAsync(queue, Math.Max(0, queue.FindIndex(s => s.Id == row.Id)), "Songs");
    }

    partial void OnTabChanged(MusicTab value)
    {
        values.Set(TabKey, value.ToString());
        Caption = CaptionOf(value);
        Changed();
    }

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var tab = Tab;
        var recent = signedIn.Api.Profiles[signedIn.ProfileId].Music.RecentlyPlayed.GetAsync(q => q.QueryParameters.Limit = RecentLimit, cancel);
        if (!genresRead) await ReadGenresAsync(cancel);
        var query = tab switch
        {
            MusicTab.Albums => AlbumSort.Identity + AlbumFilters.Identity,
            MusicTab.Artists => ArtistFilters.Identity,
            _ => SongSort.Identity + SongFilters.Identity,
        };
        var fresh = listed.GetValueOrDefault(tab) != query;
        await (tab switch
        {
            MusicTab.Albums => fresh ? Albums.StartAsync(AlbumListing(), cancel) : Albums.RefreshAsync(cancel),
            MusicTab.Artists => fresh ? Artists.StartAsync(ArtistListing(), cancel) : Artists.RefreshAsync(cancel),
            _ => fresh ? Songs.StartAsync(SongListing(), cancel) : Songs.RefreshAsync(cancel),
        });
        if (FiltersOf(tab).IsOn && await UnfilteredTotalAsync(tab, cancel) is { } total) totals[tab] = total;
        Recent.Patch((await recent)?.Items?.Select(MusicCards.Recent).OfType<Card>().DistinctBy(c => c.Key).ToList() ?? [], c => c.Key);
        listed[tab] = query;
        if (tab == Tab) Caption = CaptionOf(tab);
    }

    private async Task ReadGenresAsync(CancellationToken cancel)
    {
        // Album is the kind songs and artists are filed under too.
        var genres = await Pages.AllAsync(async offset =>
        {
            var page = await signedIn.Api.Genres.GetAsync(q =>
            {
                q.QueryParameters.Kind = AnyItemKind.Album;
                q.QueryParameters.Limit = PageSize;
                q.QueryParameters.Offset = offset;
            }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        var choices = genres.Where(g => g.Id is not null).Select(g => new ListChoice(g.Id, g.Name ?? "")).ToList();
        foreach (var filters in new[] { AlbumFilters, ArtistFilters, SongFilters }) filters.Offer(choices);
        genresRead = true;
    }

    private Func<int, CancellationToken, Task<ListPage<Card>>> AlbumListing()
    {
        var (sort, order) = ((MusicAlbumSort)AlbumSort.Chosen.Value, AlbumSort.Order(AlbumOrder.Asc, AlbumOrder.Desc));
        var (favorite, genre) = (AlbumFilters.Favorites ? true : (bool?)null, AlbumFilters.Picked.Id);
        return async (offset, cancel) =>
        {
            var page = await signedIn.Api.Music.Albums.GetAsync(q =>
            {
                (q.QueryParameters.Limit, q.QueryParameters.Offset) = (PageSize, offset);
                (q.QueryParameters.Sort, q.QueryParameters.Order) = (sort, order);
                (q.QueryParameters.Favorite, q.QueryParameters.GenreId) = (favorite, genre);
            }, cancel);
            return new([.. (page?.Items ?? []).Select(a => MusicCards.Album(a))], page?.NextOffset, page?.Total);
        };
    }

    private Func<int, CancellationToken, Task<ListPage<Card>>> ArtistListing()
    {
        var genre = ArtistFilters.Picked.Id;
        return async (offset, cancel) =>
        {
            var page = await signedIn.Api.Music.Artists.GetAsync(q =>
            {
                (q.QueryParameters.Limit, q.QueryParameters.Offset) = (PageSize, offset);
                q.QueryParameters.GenreId = genre;
            }, cancel);
            return new([.. (page?.Items ?? []).Select(MusicCards.Artist)], page?.NextOffset, page?.Total);
        };
    }

    private Func<int, CancellationToken, Task<ListPage<SongRow>>> SongListing()
    {
        var (sort, order) = ((MusicSongSort)SongSort.Chosen.Value, SongSort.Order(SongOrder.Asc, SongOrder.Desc));
        var (favorite, genre) = (SongFilters.Favorites ? true : (bool?)null, SongFilters.Picked.Id);
        return async (offset, cancel) =>
        {
            var page = await signedIn.Api.Music.Songs.GetAsync(q =>
            {
                (q.QueryParameters.Limit, q.QueryParameters.Offset) = (PageSize, offset);
                (q.QueryParameters.Sort, q.QueryParameters.Order) = (sort, order);
                (q.QueryParameters.Favorite, q.QueryParameters.GenreId) = (favorite, genre);
            }, cancel);
            var items = page?.Items ?? [];
            foreach (var song in items) songs[song.Id!.Value] = song;
            var playing = player.PlayingSongId;
            return new([.. items.Select(s => MusicCards.Song(s, "", Words.Join(s.ArtistName, s.AlbumTitle), playing))], page?.NextOffset, page?.Total);
        };
    }

    private async Task<int?> UnfilteredTotalAsync(MusicTab tab, CancellationToken cancel) => tab switch
    {
        MusicTab.Albums => (await signedIn.Api.Music.Albums.GetAsync(q => q.QueryParameters.Limit = 1, cancel))?.Total,
        MusicTab.Artists => (await signedIn.Api.Music.Artists.GetAsync(q => q.QueryParameters.Limit = 1, cancel))?.Total,
        _ => (await signedIn.Api.Music.Songs.GetAsync(q => q.QueryParameters.Limit = 1, cancel))?.Total,
    };

    private string CaptionOf(MusicTab tab)
    {
        if (!listed.ContainsKey(tab)) return "";
        var (count, noun) = tab switch
        {
            MusicTab.Albums => (Albums.Count, "album"),
            MusicTab.Artists => (Artists.Count, "artist"),
            _ => (Songs.Count, "song"),
        };
        var filtered = FiltersOf(tab).IsOn && totals.ContainsKey(tab);
        return MusicText.Count(count, filtered ? totals[tab] : count, noun, filtered);
    }

    private ListFilters FiltersOf(MusicTab tab) => tab switch
    {
        MusicTab.Albums => AlbumFilters,
        MusicTab.Artists => ArtistFilters,
        _ => SongFilters,
    };

    private void SongChanged()
    {
        MusicCards.MarkPlaying(Songs.Items, player.PlayingSongId);
        // A new album played moves Recently played.
        if (player.AlbumId is not { } album || album == heardAlbum) return;
        heardAlbum = album;
        if (Recent.FirstOrDefault()?.Route != new AlbumRoute(album)) Changed();
    }
}
