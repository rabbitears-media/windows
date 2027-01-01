using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Music;

public enum MusicTab { Albums, Artists, Songs }

/// <summary>
/// Music: Recently played above the tab's list (Albums, Artists or Songs), each with its own sort
/// and filters, all read from the replica. The tab and each sort are kept on this device; a library
/// or favorites change reloads what shows.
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

    private Guid? heardAlbum;

    public MusicViewModel(SignedIn signedIn, MusicRoute route, MusicPlayer player)
    {
        _ = route;
        this.signedIn = signedIn;
        values = new ProfileValues(signedIn);
        this.player = player;
        Selection = new(signedIn);
        AlbumSort = new(signedIn, "albums",
        [
            new("Recently added", MusicAlbumSort.Added), new("Title", MusicAlbumSort.Title),
            new("Artist", MusicAlbumSort.Artist), new("Year", MusicAlbumSort.Year),
        ]);
        SongSort = new(signedIn, "songs",
        [
            new("Title", MusicSongSort.Title), new("Artist", MusicSongSort.Artist),
            new("Album", MusicSongSort.Album), new("Recently added", MusicSongSort.Added),
        ]);
        AlbumFilters = new(signedIn, "albums", false, true, "Genre", offersDownloaded: true);
        ArtistFilters = new(signedIn, "artists", false, true, "Genre", offersDownloaded: true);
        SongFilters = new(signedIn, "songs", false, true, "Genre", offersDownloaded: true);
        if (signedIn.Downloads is { } downloads)
            Follow(downloads.OnFilterChanged(() =>
            {
                foreach (var filters in new[] { AlbumFilters, ArtistFilters, SongFilters }) filters.DownloadsMoved();
                Changed();
            }));
        foreach (var sort in new[] { AlbumSort, SongSort }) sort.Changed += Changed;
        foreach (var filters in new[] { AlbumFilters, ArtistFilters, SongFilters }) filters.Changed += Changed;
        Tab = Enum.TryParse<MusicTab>(values.Get(TabKey), out var tab) ? tab : MusicTab.Albums;
        UseSelection();
        heardAlbum = player.AlbumId;
        Views = new KindViews(signedIn, PlaylistKind.Music, false);
        Views.PropertyChanged += (sender, e) =>
        {
            if (e.PropertyName == nameof(KindViews.Current) && Views.Current is not null) Selection.End();
        };
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Library);
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Favorites, _ => Filters.Favorites);
        Follow(signedIn.Sync.Replica.OnChange(c =>
        {
            if (c.Group == ReplicaGroup.Favorites) _ = StarsMovedAsync();
        }));
        Follow(player.OnSongChanged(SongChanged));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Sort), nameof(Filters))]
    public partial MusicTab Tab { get; set; }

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

    /// <summary>Albums and music playlists the profile played last, newest first.</summary>
    public ObservableCollection<Card> Recent { get; } = [];

    public PagedList<Card> Albums { get; } = new(c => c.Key);

    public PagedList<Card> Artists { get; } = new(c => c.Key);

    /// <summary>Each row's Detail is "Artist · Album".</summary>
    public PagedList<SongRow> Songs { get; } = new(r => r.Key);

    /// <summary>The picks of the tab's list; each tab selects its own kind.</summary>
    public LibrarySelection Selection { get; }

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

    /// <summary>Queues a song's star; the replica's change marks its row.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task StarSongAsync(SongRow row)
    {
        try
        {
            await (row.Favorite ? signedIn.Sync.Queue.DeleteFavoriteAsync(row.Id, signedIn.ProfileId) : signedIn.Sync.Queue.PutFavoriteAsync(row.Id, signedIn.ProfileId));
        }
        catch (Exception e)
        {
            player.Tell(Describe(e));
        }
    }

    private async Task StarsMovedAsync() =>
        MusicCards.MarkFavorites(Songs.Items, await signedIn.Sync.Replica.ReadAsync(db => CatalogRows.Favorites(db, signedIn.ProfileId)));

    partial void OnTabChanged(MusicTab value)
    {
        values.Set(TabKey, value.ToString());
        UseSelection();
        Caption = CaptionOf(value);
        Changed();
    }

    private void UseSelection() => Selection.Use(
        Tab switch { MusicTab.Albums => SelectKind.Album, MusicTab.Artists => SelectKind.Artist, _ => SelectKind.Song },
        Tab switch
        {
            MusicTab.Albums => SelectionSource.Of(Albums, SelectionSource.Id),
            MusicTab.Artists => SelectionSource.Of(Artists, SelectionSource.Id),
            _ => SelectionSource.Of(Songs, row => row.Id),
        });

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var tab = Tab;
        var (replica, profile) = (signedIn.Sync.Replica, signedIn.ProfileId);
        var (recent, genres, unfiltered) = await replica.ReadAsync(db => (
            MusicRows.Recent(db, profile, RecentLimit),
            MusicRows.Genres(db, profile),
            tab switch
            {
                MusicTab.Albums => MusicRows.CountAlbums(db, profile, new()),
                MusicTab.Artists => MusicRows.CountArtists(db, profile, new()),
                _ => MusicRows.CountSongs(db, profile, new()),
            }));
        var choices = genres.Where(g => g.Id is not null).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new ListChoice(g.Id, g.Name ?? "")).ToList();
        foreach (var filters in new[] { AlbumFilters, ArtistFilters, SongFilters }) filters.Offer(choices);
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
        totals[tab] = unfiltered;
        Recent.Patch(recent.Select(MusicCards.Recent).OfType<Card>().DistinctBy(c => c.Key).ToList(), c => c.Key);
        listed[tab] = query;
        if (tab == Tab) Caption = CaptionOf(tab);
    }

    private Func<int, CancellationToken, Task<ListPage<Card>>> AlbumListing() =>
        Listing(new MusicFilter { AlbumSort = (MusicAlbumSort)AlbumSort.Chosen.Value, Reversed = AlbumSort.Reversed, Favorites = AlbumFilters.Favorites, GenreId = AlbumFilters.Picked.Id, Only = AlbumFilters.Only, Limit = PageSize },
            MusicRows.Albums, MusicRows.CountAlbums, rows => rows.Select(a => MusicCards.Album(a)));

    private Func<int, CancellationToken, Task<ListPage<Card>>> ArtistListing() =>
        Listing(new MusicFilter { Favorites = ArtistFilters.Favorites, GenreId = ArtistFilters.Picked.Id, Only = ArtistFilters.Only, Limit = PageSize },
            MusicRows.Artists, MusicRows.CountArtists, rows => rows.Select(MusicCards.Artist));

    private Func<int, CancellationToken, Task<ListPage<SongRow>>> SongListing()
    {
        // Each page's read takes the stars with it, for the rows it shapes.
        var starred = new HashSet<Guid>();
        return Listing(new MusicFilter { SongSort = (MusicSongSort)SongSort.Chosen.Value, Reversed = SongSort.Reversed, Favorites = SongFilters.Favorites, GenreId = SongFilters.Picked.Id, Only = SongFilters.Only, Limit = PageSize },
            (db, profile, filter) =>
            {
                starred = CatalogRows.Favorites(db, profile);
                return MusicRows.Songs(db, profile, filter);
            }, MusicRows.CountSongs, rows =>
            {
                var items = rows.ToList();
                foreach (var song in items) songs[song.Id!.Value] = song;
                var playing = player.PlayingSongId;
                return items.Select(s => MusicCards.Song(s, "", Words.Join(s.ArtistName, s.AlbumTitle), playing, favorite: starred.Contains(s.Id!.Value)));
            });
    }

    /// <summary>A listing's pages read from the replica; its size is counted with the first.</summary>
    private Func<int, CancellationToken, Task<ListPage<TRow>>> Listing<TModel, TRow>(
        MusicFilter filter, Func<SqliteConnection, Guid, MusicFilter, (List<TModel> Rows, int? Next)> read,
        Func<SqliteConnection, Guid, MusicFilter, int> count, Func<IEnumerable<TModel>, IEnumerable<TRow>> shape)
    {
        var (replica, profile) = (signedIn.Sync.Replica, signedIn.ProfileId);
        int? total = null;
        return async (offset, _) =>
        {
            var (rows, next, counted) = await replica.ReadAsync(db =>
            {
                var page = filter with { Offset = offset };
                var (found, following) = read(db, profile, page);
                return (found, following, offset == 0 ? count(db, profile, page) : (int?)null);
            });
            total = counted ?? total;
            return new([.. shape(rows)], next, total);
        };
    }

    private string CaptionOf(MusicTab tab)
    {
        if (!listed.ContainsKey(tab)) return "";
        var (count, noun) = tab switch
        {
            MusicTab.Albums => (Albums.Count, "album"),
            MusicTab.Artists => (Artists.Count, "artist"),
            _ => (Songs.Count, "song"),
        };
        if (count == 0 && FiltersOf(tab).DownloadedEmpty is { } nothing) return nothing;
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
