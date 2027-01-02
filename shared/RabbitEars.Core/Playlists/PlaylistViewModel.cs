using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Playlists;

/// <summary>
/// One entry of a playlist. Number is its place from 1; Detail what it stands for; Route the page
/// choosing it opens, null for a song or video, which plays; WatchStep 0 to 100 (see WatchSteps), 100,
/// no mark, for a song, album, artist or collection. Progress, 0 to 100, fills its bar: a movie's or
/// episode's saved place in the edition the entry plays, or a video's place; 0 draws none. Length is
/// the clock of a song, episode or video, "" for any other.
/// </summary>
public sealed record EntryRow(Guid Id, string Number, string Title, string Detail, string? Artwork, CardShape Shape, int WatchStep, double Progress, bool IsCurrent, Route? Route)
{
    public bool HasProgress => Progress > 0;

    /// <summary>What its menu's Add to playlist and Add to station add: what the entry stands for, in the edition the server chooses; null for a kind this client does not know.</summary>
    public AddTarget? Add { get; init; }

    /// <summary>The song a song entry plays, which its star marks; null for any other entry.</summary>
    public Guid? Song { get; init; }

    public bool IsSong => Song is not null;

    public string Length { get; init; } = "";

    /// <summary>The video a video entry plays, for its menu; null for any other entry.</summary>
    public Guid? Video { get; init; }

    public bool Favorite { get; init; }
}

/// <summary>A music playlist to play: Screens hands it to the session's music player.</summary>
public sealed record MusicPlaylistPlay(Guid PlaylistId, string Name, IReadOnlyList<MusicSong> Songs, int Start, bool Shuffled);

/// <summary>
/// A playlist: its entries; Play or Resume, Shuffle, playing from an entry, the profile's
/// place in it, Watched and Favorite, and for those who may, renaming, deleting, reordering and
/// removing entries.
/// </summary>
public sealed partial class PlaylistViewModel : ScreenViewModel
{
    private readonly SignedIn signedIn;
    private readonly Guid id;
    private readonly List<PlaylistEntry> entries = [];
    private List<PlaylistPlayOrderItem> order = [];
    private Playlist? playlist;
    private PlaylistProgress? place;
    private PlaylistPlayOrderItem? playRow;
    private HashSet<Guid> itemIds = [];
    private Dictionary<Guid, WatchState> states = [];
    private Dictionary<Guid, int> seasons = [];
    private HashSet<Guid> starred = [];

    /// <summary>
    /// The view model of playlist id, read now, for a menu that offers what the playlist's page does. It is
    /// never shown, so its Delete leaves the screen that asked be: dispose it once the menu is done. Its
    /// Error says why the read failed.
    /// </summary>
    public static async Task<PlaylistViewModel> ReadMenuAsync(SignedIn signedIn, Guid id)
    {
        var menu = (PlaylistViewModel)Screens.Create(new PlaylistRoute(id), signedIn);
        await menu.ReloadAsync();
        return menu;
    }

    public PlaylistViewModel(SignedIn signedIn, PlaylistRoute route)
    {
        this.signedIn = signedIn;
        id = route.PlaylistId;
        Follow(signedIn.OnReach(ReachChanged));
        var replica = signedIn.Sync.Replica;
        var mine = new RowKey(signedIn.ProfileId, id);
        // An entry or share change names no playlist, so it may be this one's; a playlist's own row names it.
        FollowReplica(replica, ReplicaGroup.Playlists, c => c.Rows is null || c.Rows.Keys.Any(t => t != "playlist") || c.Names("playlist", new RowKey(id)));
        FollowReplica(replica, ReplicaGroup.Progress, c => c.Names("playlist_progress", mine));
        // A music list's songs show their stars, so any star may be one of them.
        FollowReplica(replica, ReplicaGroup.Favorites, c => IsMusic || c.Names("favorite_playlist", mine));
        // What a smart playlist lists is decided by rules over any title, so any watch mark may move its totals.
        FollowReplica(replica, ReplicaGroup.Watched, c => !IsSmart && c.Ids?.Overlaps(itemIds) == true);
        FollowReplicaPaced(replica, ReplicaGroup.Watched, TimeSpan.FromSeconds(60), signedIn.Time, _ => IsSmart);
    }

    /// <summary>The music player takes this; raised by Play, Shuffle and playing from an entry of a music playlist.</summary>
    public event Action<MusicPlaylistPlay>? MusicPlayRequested;

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    public PlaylistKind? Kind => playlist?.Kind;

    /// <summary>"3 movies · 6h 10m".</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>"Shared by Ann" for a playlist shared with the profile; null for its own.</summary>
    [ObservableProperty]
    public partial string? SharedBy { get; private set; }

    /// <summary>Rules choose its entries; they cannot be changed by hand.</summary>
    [ObservableProperty]
    public partial bool IsSmart { get; private set; }

    [ObservableProperty]
    public partial bool IsMusic { get; private set; }

    /// <summary>Server-relative URL of its image, else the poster of its first title; null draws a placeholder.</summary>
    [ObservableProperty]
    public partial string? Artwork { get; private set; }

    /// <summary>The playlist's id, which its downloaded mark names.</summary>
    public Guid PlaylistId => id;

    /// <summary>Shared with the profile, or by it: its art wears the shared mark.</summary>
    [ObservableProperty]
    public partial bool IsShared { get; private set; }

    /// <summary>The owner set an image of its own: Remove image applies.</summary>
    [ObservableProperty]
    public partial bool HasImage { get; private set; }

    /// <summary>An adult who owns it or may write to it, and its entries are not chosen by rules.</summary>
    [ObservableProperty]
    public partial bool CanEditEntries { get; private set; }

    /// <summary>The owner, an adult: rename, delete, share and set its image.</summary>
    [ObservableProperty]
    public partial bool CanManage { get; private set; }

    /// <summary>The owner's smart playlist: its rules may be edited.</summary>
    [ObservableProperty]
    public partial bool CanEditRules { get; private set; }

    /// <summary>"Play", or "Resume" while the profile is part of the way through it; where the server has runs, "Start", "Continue" or "Rewatch".</summary>
    [ObservableProperty]
    public partial string PlayLabel { get; private set; } = "Play";

    /// <summary>What Play plays, "4 of 27 · Captain Marvel"; null for music, which plays from its top.</summary>
    [ObservableProperty]
    public partial string? PlaySpan { get; private set; }

    [ObservableProperty]
    public partial bool CanPlay { get; private set; }

    /// <summary>The title or video Play plays, which a Watch Together here plays too; null for music, and without one.</summary>
    [ObservableProperty]
    public partial Guid? PlayItemId { get; private set; }

    /// <summary>Play can start now: off while what it plays needs a server that doesn't answer.</summary>
    public bool PlaysNow => signedIn.Plays(PlayItemId ?? id);

    /// <summary>Not known offline: Smart rules, which need the server, are on.</summary>
    public bool Online => !signedIn.Offline;

    partial void OnPlayItemIdChanged(Guid? value) => ReachChanged();

    private void ReachChanged()
    {
        OnPropertyChanged(nameof(PlaysNow));
        OnPropertyChanged(nameof(Online));
        PlayCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Being played and not finished: Start over, Skip to next and Clear progress apply.</summary>
    [ObservableProperty]
    public partial bool HasProgress { get; private set; }

    /// <summary>"Nothing in this playlist yet." while it has no entries, else "".</summary>
    [ObservableProperty]
    public partial string EmptyNote { get; private set; } = "";

    /// <summary>A movies, TV or YouTube playlist: Watched applies.</summary>
    [ObservableProperty]
    public partial bool CanMarkWatched { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatchedLabel))]
    public partial int WatchStep { get; private set; }

    /// <summary>"Mark as Watched", or "Mark as Unwatched" once every row is watched.</summary>
    public string WatchedLabel => WatchSteps.ButtonLabel(WatchStep);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteLabel))]
    public partial bool IsFavorite { get; private set; }

    /// <summary>"Favorite", or "Unfavorite" for one of the profile's favorites.</summary>
    public string FavoriteLabel => IsFavorite ? "Unfavorite" : "Favorite";

    /// <summary>Why the last action failed; null after one that succeeds.</summary>
    [ObservableProperty]
    public partial string? ActionError { get; private set; }

    public ObservableCollection<EntryRow> Entries { get; } = [];

    /// <summary>Shuffle's source of chance.</summary>
    internal Random Random { get; set; } = Random.Shared;

    public const string DeleteMessage = "Everything in it stays in your libraries.";

    /// <summary>The title of the confirmation to show before <see cref="DeleteCommand"/>.</summary>
    public string DeleteQuestion => $"Delete “{Name}”?";

    /// <summary>What Add to playlist and Add to station put elsewhere: what its entries stand for; null until it has a title, song or video in it.</summary>
    public AddTarget? Adds => Kind is { } kind && entries.Any(e => e.ItemId is not null) ? new(kind, PlaylistId: id) : null;

    /// <summary>The dialog for adding people to it; null for anyone but its owner.</summary>
    public PlaylistSharesViewModel? CreateShares() => CanManage ? new PlaylistSharesViewModel(signedIn, id, Name) : null;

    /// <summary>The Set image dialog, which reloads this screen once it changes the image; null for anyone but its owner.</summary>
    public PlaylistImageViewModel? CreateImageEditor() => CanManage ? new PlaylistImageViewModel(signedIn, id, HasImage, ReloadAsync) : null;

    /// <summary>The dialog for the rules of an owner's smart playlist; null for any other, and offline.</summary>
    public SmartRulesViewModel? CreateRulesEditor() =>
        playlist is not null && CanEditRules && Online ? new SmartRulesViewModel(signedIn, SmartRulesTarget.ForPlaylist(playlist)) : null;

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        var read = await signedIn.Sync.Replica.ReadAsync(db =>
        {
            if (PlaylistRows.One(db, profile, id) is not { } found) return null;
            var all = PlaylistRows.Entries(db, profile, id);
            var rows = PlaylistRows.PlayOrder(db, profile, id);
            var watched = ReplicaRows.WatchStates(db, profile, rows.Where(r => r.Item is not null).Select(r => r.ItemId).OfType<Guid>().Distinct().ToList());
            var shows = all.Where(e => e.Kind == PlaylistEntryKind.Show).Select(e => e.ItemId).OfType<Guid>().ToList();
            return new Loaded(found, all, rows, watched, CatalogRows.Favorites(db, profile), PlaylistRows.Anchor(db, profile, id, rows), PlaylistRows.SeasonCounts(db, profile, shows));
        }) ?? throw new InvalidOperationException("This playlist isn’t available.");
        var music = read.Playlist.Kind == PlaylistKind.Music;
        var progress = music ? null : await ReadProgressAsync(read.Anchor, cancel);
        var resumes = progress is { Status: not ContainerProgressStatus.Complete, Index: { } i, Count: { } c } && i < c;
        // On a server with runs, with none active a partly watched playlist plays its first unwatched row.
        var runs = !music && signedIn.Features.Has(ServerFeatures.ShowRuns);
        var done = read.States.Where(s => s.Watched == true && s.ItemId is not null).Select(s => s.ItemId!.Value).ToHashSet();
        var rowsDone = read.Order.Count(r => r.ItemId is { } item && done.Contains(item));
        var unwatched = runs && !resumes && rowsDone > 0 && rowsDone < read.Order.Count ? read.Order.FindIndex(r => r.ItemId is { } item && !done.Contains(item)) : -1;
        var index = resumes ? Math.Min(progress!.Index!.Value, Math.Max(0, read.Order.Count - 1)) : Math.Max(0, unwatched);
        playWord = runs ? RunWords.Of(resumes, read.Order.Count, rowsDone) : null;
        var row = music || read.Order.Count == 0 ? null : read.Order[index];
        starred = read.Starred;
        seasons = read.Seasons;
        IsFavorite = starred.Contains(id);
        (playlist, place, playRow, order) = (read.Playlist, resumes ? progress : null, row, read.Order);
        states = read.States.Where(s => s.ItemId is not null).GroupBy(s => s.ItemId!.Value).ToDictionary(g => g.Key, g => g.First());
        entries.Clear();
        entries.AddRange(read.Entries);
        Render(index);
    }

    private sealed record Loaded(Playlist Playlist, List<PlaylistEntry> Entries, List<PlaylistPlayOrderItem> Order, List<WatchState> States, HashSet<Guid> Starred, PlaylistProgress? Anchor, Dictionary<Guid, int> Seasons);

    /// <summary>The server's place, where it answers: none on a 404; the replica's anchor on any other failure or a status this client does not know.</summary>
    private async Task<PlaylistProgress?> ReadProgressAsync(PlaylistProgress? anchor, CancellationToken cancel)
    {
        try
        {
            var answer = await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].Progress.GetAsync(cancellationToken: cancel).OrNoneAsync();
            return answer is null || answer.Status is not null ? answer : anchor;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return anchor;
        }
    }

    private string? playWord;

    /// <summary>The server has runs: a place is dismissed rather than cleared.</summary>
    public bool Runs => signedIn.Features.Has(ServerFeatures.ShowRuns);

    /// <summary>"Dismiss" where the server has runs, else "Clear progress": what ends the profile's place in it.</summary>
    public string ClearLabel => Runs ? "Dismiss" : "Clear progress";

    private int PlayIndex => place is { Index: { } i } ? i : unwatchedIndex;

    private int unwatchedIndex;

    private void Render(int index)
    {
        if (playlist is not { } p) return;
        var adult = signedIn.IsAdult();
        Name = p.Name ?? "";
        Summary = PlaylistText.Summary(p);
        SharedBy = PlaylistText.SharedBy(p);
        IsSmart = p.Smart == true;
        IsShared = p.Shared == true;
        IsMusic = p.Kind == PlaylistKind.Music;
        HasImage = !string.IsNullOrEmpty(p.ImageUrl);
        Artwork = HasImage ? p.ImageUrl : string.IsNullOrEmpty(p.PosterUrl) ? null : p.PosterUrl;
        CanEditEntries = adult && p.Access is PlaylistAccess.Owner or PlaylistAccess.Write && !IsSmart;
        CanManage = adult && p.Access == PlaylistAccess.Owner;
        CanEditRules = CanManage && IsSmart;
        CanMarkWatched = !IsMusic && p.WatchStep is not null;
        WatchStep = p.WatchStep ?? WatchSteps.Unwatched;
        HasProgress = place is not null;
        PlayLabel = playWord ?? (HasProgress ? "Resume" : "Play");
        unwatchedIndex = place is null ? index : 0;
        CanPlay = IsMusic ? (p.ItemCount ?? 0) > 0 : playRow is not null;
        PlayItemId = IsMusic ? null : playRow?.ItemId;
        PlaySpan = playRow is { } r && !IsMusic ? $"{index + 1} of {p.ItemCount ?? 0} · {RowTitle(r)}" : null;
        itemIds = [.. entries.Select(e => e.ItemId).Concat(order.Select(r => r.ItemId)).OfType<Guid>()];
        OnPropertyChanged(nameof(Kind));
        OnPropertyChanged(nameof(DeleteQuestion));
        RenderEntries();
        EmptyNote = entries.Count == 0 ? "Nothing in this playlist yet." : "";
    }

    private void RenderEntries()
    {
        Entries.Patch([.. entries.Select((e, i) => Row(e, i))], r => r.Id);
        OnPropertyChanged(nameof(Adds));
    }

    private EntryRow Row(PlaylistEntry e, int index)
    {
        var (art, shape) = e.Kind switch
        {
            PlaylistEntryKind.Episode => (e.Show?.PosterUrl ?? e.Item?.PosterUrl, CardShape.Poster),
            PlaylistEntryKind.Song => (e.Song?.PosterUrl, CardShape.Square),
            PlaylistEntryKind.Album => (e.Album?.PosterUrl, CardShape.Square),
            PlaylistEntryKind.Artist => (e.Artist?.PosterUrl, CardShape.Square),
            PlaylistEntryKind.Video => (e.Video?.PosterUrl, CardShape.Landscape),
            PlaylistEntryKind.Channel => (e.Channel?.PosterUrl, CardShape.Landscape),
            PlaylistEntryKind.Collection => (e.Collection?.PosterUrl, CardShape.Poster),
            _ => (e.Item?.PosterUrl, CardShape.Poster),
        };
        Route? route = e.Kind switch
        {
            PlaylistEntryKind.Movie or PlaylistEntryKind.Show or PlaylistEntryKind.Season or PlaylistEntryKind.Episode when e.ItemId is { } item => new ItemRoute(item),
            PlaylistEntryKind.Album when e.Album?.Id is { } album => new AlbumRoute(album),
            PlaylistEntryKind.Artist when e.Artist?.Id is { } artist => new ArtistRoute(artist),
            PlaylistEntryKind.Channel when e.Channel?.Id is { } channel => new ChannelRoute(channel),
            PlaylistEntryKind.Collection when (e.CollectionId ?? e.Collection?.Id) is { } collection => new CollectionRoute(collection),
            _ => null,
        };
        var entryId = e.Id ?? Guid.Empty;
        return new EntryRow(entryId, (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), PlaylistText.EntryTitle(e), PlaylistText.EntryDetail(e, SeasonsOf(e)),
            string.IsNullOrEmpty(art) ? null : art, shape,
            e.Kind is PlaylistEntryKind.Song or PlaylistEntryKind.Album or PlaylistEntryKind.Artist or PlaylistEntryKind.Collection ? WatchSteps.Watched : e.WatchStep ?? 0, Progress(e), place?.EntryId is { } current && current == entryId, route)
        {
            Add = AddOf(e),
            Song = e.Kind == PlaylistEntryKind.Song ? e.ItemId : null,
            Video = e.Kind == PlaylistEntryKind.Video ? e.ItemId : null,
            Length = e.Kind is PlaylistEntryKind.Song or PlaylistEntryKind.Episode or PlaylistEntryKind.Video ? TimeText.Clock((e.DurationMs ?? 0) / 1000.0) : "",
            Favorite = e.Kind == PlaylistEntryKind.Song && e.ItemId is { } song && starred.Contains(song),
        };
    }

    private int? SeasonsOf(PlaylistEntry e) =>
        e.Kind != PlaylistEntryKind.Show ? null : e.ItemId is { } show && seasons.TryGetValue(show, out var count) ? count : 0;

    private static AddTarget? AddOf(PlaylistEntry e) => (e.Kind, e.ItemId) switch
    {
        (PlaylistEntryKind.Collection, _) => (e.CollectionId ?? e.Collection?.Id) is { } collection ? new(PlaylistKind.Movies, CollectionId: collection) : null,
        (PlaylistEntryKind.Movie, { } item) => new(PlaylistKind.Movies, item),
        (PlaylistEntryKind.Show or PlaylistEntryKind.Season or PlaylistEntryKind.Episode, { } item) => new(PlaylistKind.Tv, item),
        (PlaylistEntryKind.Song or PlaylistEntryKind.Album or PlaylistEntryKind.Artist, { } item) => new(PlaylistKind.Music, item),
        (PlaylistEntryKind.Video or PlaylistEntryKind.Channel, { } item) => new(PlaylistKind.Youtube, item),
        _ => null,
    };

    private double Progress(PlaylistEntry e)
    {
        if (e.Kind == PlaylistEntryKind.Video)
            return e.Video is { PositionMs: > 0 and var at, DurationMs: > 0 and var length } ? Math.Min(100, at * 100.0 / length) : 0;
        if (e.Kind is PlaylistEntryKind.Movie or PlaylistEntryKind.Episode)
        {
            var length = e.DurationMs is > 0 and var ms ? ms : e.Item?.Metadata?.RuntimeMinutes * 60_000L ?? 0;
            return e.ItemId is { } item && states.TryGetValue(item, out var s) && s.PositionMs is > 0 and var at
                && (e.EditionId is null || s.EditionId == e.EditionId) && length > 0
                ? Math.Min(100, at * 100.0 / length)
                : 0;
        }
        return 0;
    }

    private static string RowTitle(PlaylistPlayOrderItem row) => row.Item is { } item ? Titles.Title(item) : row.Video?.Title ?? row.Song?.Title ?? "";

    [RelayCommand(CanExecute = nameof(PlaysNow))]
    private Task PlayAsync() => Guarded(async () =>
    {
        if (IsMusic) await PlayMusicAsync(null, false);
        else if (playRow is { } row) PlayRow(row, PlayIndex, null);
    });

    [RelayCommand]
    private Task ShuffleAsync() => Guarded(async () =>
    {
        if (IsMusic)
        {
            await PlayMusicAsync(null, true);
            return;
        }
        var heads = order.Where(r => r.ItemId is { } item && (r.Item is not null || r.Video is not null) && signedIn.Plays(item)).ToArray();
        if (heads.Length == 0) return;
        Random.Shuffle(heads);
        signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(heads[0].ItemId!.Value)
        {
            EditionId = heads[0].EditionId,
            PositionMs = 0,
            Queue = [.. heads.Skip(1).Select(r => r.ItemId!.Value)],
        }));
    });

    /// <summary>Plays the playlist from an entry; an entry standing for nothing now, as a show without episodes, plays nothing.</summary>
    [RelayCommand]
    private Task PlayEntryAsync(EntryRow row) => Guarded(async () =>
    {
        var at = entries.FindIndex(e => e.Id == row.Id);
        if (at < 0) return;
        if (IsMusic)
        {
            await PlayMusicAsync(entries[at].Id, false);
            return;
        }
        if (StartOfEntry(entries[at].Id!.Value) is { } start) PlayRow(order[start], start, null);
    });

    /// <summary>Opens what the row names, or plays from it when it names a page of no kind (a song or video).</summary>
    [RelayCommand]
    private Task OpenAsync(EntryRow row)
    {
        if (row.Route is { } route)
        {
            signedIn.Navigator.Go(route);
            return Task.CompletedTask;
        }
        return PlayEntryAsync(row);
    }

    private void PlayRow(PlaylistPlayOrderItem row, int index, long? positionMs)
    {
        if (row.ItemId is not { } item || !signedIn.Plays(item)) return;
        signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(item) { EditionId = row.EditionId, PlaylistId = id, Index = index, PositionMs = positionMs }));
    }

    /// <summary>
    /// The play-order row Play on an entry starts from, where Play on what it holds would start
    /// among its rows: of episodes the one in progress played last, else the one after the last
    /// watched, else the first unwatched; of movies the same short of the first unwatched; of videos
    /// the newest in progress, else the newest; else its first row. Null when it has no rows.
    /// </summary>
    private int? StartOfEntry(Guid entry)
    {
        var own = Enumerable.Range(0, order.Count).Where(i => order[i].EntryId == entry).ToList();
        if (own.Count == 0) return null;
        WatchState? State(int row) => order[row].ItemId is { } item && states.TryGetValue(item, out var state) ? state : null;
        int? Latest(Func<WatchState, bool> holds) =>
            own.Where(i => State(i) is { } s && holds(s)).OrderByDescending(i => State(i)!.LastPlayedAt ?? DateTimeOffset.MinValue).Cast<int?>().FirstOrDefault();
        int? ResumePoint() => Latest(s => s.PositionMs > 0)
            ?? (Latest(s => s.Watched == true) is { } last && own.IndexOf(last) + 1 < own.Count ? own[own.IndexOf(last) + 1] : null);
        var newest = own.Where(i => order[i].Video is not null)
            .OrderByDescending(i => order[i].Video!.PublishedOn is { } d ? new DateOnly(d.Year, d.Month, d.Day) : DateOnly.MinValue).ToList();
        return order[own[0]].Kind switch
        {
            PlaylistEntryKind.Episode => ResumePoint() ?? own.Cast<int?>().FirstOrDefault(i => State(i!.Value)?.Watched != true) ?? own[0],
            PlaylistEntryKind.Movie => ResumePoint() ?? own[0],
            PlaylistEntryKind.Video => newest.Cast<int?>().FirstOrDefault(i => order[i!.Value].Video!.PositionMs > 0) ?? newest.Cast<int?>().FirstOrDefault() ?? own[0],
            _ => own[0],
        };
    }

    private Task PlayMusicAsync(Guid? fromEntry, bool shuffled)
    {
        var songs = order.Where(r => r.Song is not null).ToList();
        var start = fromEntry is { } entry ? songs.FindIndex(r => r.EntryId == entry) : 0;
        if (songs.Count == 0 || start < 0) return Task.CompletedTask;
        MusicPlayRequested?.Invoke(new MusicPlaylistPlay(id, Name, [.. songs.Select(r => r.Song!)], shuffled ? 0 : start, shuffled));
        return Task.CompletedTask;
    }

    /// <summary>Plays from the first row, which it also makes the profile's place.</summary>
    [RelayCommand]
    private Task StartOverAsync() => Guarded(async () =>
    {
        if (order.FirstOrDefault() is not { ItemId: { } first } row) return;
        await signedIn.Sync.Queue.MovePlaylistProgressAsync(signedIn.ProfileId, id, 0, first, restart: true);
        PlayRow(row, 0, 0);
    });

    /// <summary>Moves the place past the row it is on.</summary>
    [RelayCommand]
    private Task SkipToNextAsync() => Guarded(async () =>
    {
        if (place is not { Index: { } index } || playRow?.ItemId is not { } item) return;
        (int, Guid)? landing = order.ElementAtOrDefault(index + 1)?.ItemId is { } next ? (index + 1, next) : null;
        await signedIn.Sync.Queue.MovePlaylistProgressAsync(signedIn.ProfileId, id, index, item, skip: true, landing: landing);
        await ReloadAsync();
    });

    [RelayCommand]
    private Task ClearProgressAsync() => Guarded(async () =>
    {
        await signedIn.Sync.Queue.ClearPlaylistProgressAsync(signedIn.ProfileId, id);
        await ReloadAsync();
    });

    /// <summary>Marks every row of its play order watched, or unwatched once all are; its place stays.</summary>
    [RelayCommand]
    private Task ToggleWatchedAsync() => Guarded(async () =>
    {
        var rows = order.Where(r => r.Kind is PlaylistEntryKind.Movie or PlaylistEntryKind.Episode or PlaylistEntryKind.Video).Select(r => r.ItemId).OfType<Guid>().Distinct().ToList();
        await signedIn.Sync.Queue.PutWatchStatesAsync(WatchSteps.Toggled(WatchStep), rows, signedIn.ProfileId);
        await ReloadAsync();
    });

    [RelayCommand]
    private Task ToggleFavoriteAsync() => Guarded(async () =>
    {
        var on = !IsFavorite;
        if (on) await signedIn.Sync.Queue.PutFavoriteAsync(id, signedIn.ProfileId);
        else await signedIn.Sync.Queue.DeleteFavoriteAsync(id, signedIn.ProfileId);
        IsFavorite = on;
    });

    /// <summary>Stars or unstars a song entry's song; the replica's change marks its row.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task StarSongAsync(EntryRow row) => Guarded(async () =>
    {
        if (row.Song is not { } song) return;
        var queue = signedIn.Sync.Queue;
        await (row.Favorite ? queue.DeleteFavoriteAsync(song, signedIn.ProfileId) : queue.PutFavoriteAsync(song, signedIn.ProfileId));
    });

    /// <summary>Removes the owner's image, so its first title's poster shows again; the server does it and the replica follows.</summary>
    [RelayCommand]
    private Task RemoveImageAsync() => Guarded(async () =>
    {
        await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].Image.DeleteAsync();
        signedIn.Sync.Engine.Wake();
        await ReloadAsync();
    });

    /// <summary>Takes the entry out of the playlist.</summary>
    [RelayCommand]
    private Task RemoveEntryAsync(EntryRow row) => Guarded(async () =>
    {
        await signedIn.Sync.Queue.RemovePlaylistEntryAsync(signedIn.ProfileId, id, row.Id);
        await ReloadAsync();
    });

    /// <summary>Moves the entry to <paramref name="toIndex"/> among the entries shown, which the list shows at once.</summary>
    public async Task MoveEntryAsync(EntryRow row, int toIndex)
    {
        var from = entries.FindIndex(e => e.Id == row.Id);
        if (from < 0 || toIndex < 0 || toIndex >= entries.Count || toIndex == from) return;
        var entry = entries[from];
        entries.RemoveAt(from);
        entries.Insert(toIndex, entry);
        RenderEntries();
        // The entry lands after the one shown above it, whatever entries hidden from this profile lie between.
        var after = toIndex > 0 ? entries[toIndex - 1].Id : null;
        await Guarded(async () =>
        {
            try
            {
                var rank = await signedIn.Sync.Replica.ReadAsync(db => PlaylistRows.RankAfter(db, id, row.Id, after));
                await signedIn.Sync.Queue.RankPlaylistEntryAsync(signedIn.ProfileId, id, row.Id, entry.ItemId, entry.CollectionId, rank);
            }
            catch
            {
                await ReloadAsync();
                throw;
            }
        });
    }

    /// <summary>Renames the playlist. False for a blank name or a refusal, which <see cref="ActionError"/> words.</summary>
    public async Task<bool> RenameAsync(string name, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(name) || playlist?.Kind is not { } kind) return false;
        return await Guarded(async () =>
        {
            await signedIn.Sync.Queue.RenamePlaylistAsync(signedIn.ProfileId, id, Access.Truncate(name.Trim(), 100), kind);
            await ReloadAsync();
        });
    }

    /// <summary>
    /// Deletes the playlist, then leaves its page while it is shown; a tile's menu, which only reads it,
    /// stays where it is. The page asks <see cref="DeleteQuestion"/> and <see cref="DeleteMessage"/> first.
    /// </summary>
    [RelayCommand]
    private Task DeleteAsync() => Guarded(async () =>
    {
        await signedIn.Sync.Queue.DeletePlaylistAsync(signedIn.ProfileId, id);
        if (IsShown) signedIn.Navigator.Back();
    });

    private async Task<bool> Guarded(Func<Task> act)
    {
        ActionError = null;
        try
        {
            await act();
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ActionError = Access.Say(e);
            return false;
        }
    }
}
