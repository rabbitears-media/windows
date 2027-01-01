using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Playlists;

/// <summary>
/// One entry of a playlist. Number is its place from 1; Detail what it stands for; Route the page
/// choosing it opens, null for a song or video, which plays; WatchStep 0 to 100 (see WatchSteps).
/// Progress, 0 to 100, fills its bar: a movie's or episode's saved place in the edition the entry
/// plays, a video's place, else a container's partial watch step; 0 draws none.
/// </summary>
public sealed record EntryRow(Guid Id, string Number, string Title, string Detail, string? Artwork, CardShape Shape, int WatchStep, double Progress, bool IsCurrent, Route? Route)
{
    public bool HasProgress => Progress > 0;

    /// <summary>What its menu's Add to playlist and Add to station add: what the entry stands for, in the edition the server chooses; null for a kind this client does not know.</summary>
    public AddTarget? Add { get; init; }
}

/// <summary>A music playlist to play: Screens hands it to the session's music player.</summary>
public sealed record MusicPlaylistPlay(Guid PlaylistId, string Name, IReadOnlyList<MusicSong> Songs, int Start, bool Shuffled);

/// <summary>
/// A playlist: its entries, paged; Play or Resume, Shuffle, playing from an entry, the profile's
/// place in it, Watched and Favorite, and for those who may, renaming, deleting, reordering and
/// removing entries.
/// </summary>
public sealed partial class PlaylistViewModel : ScreenViewModel, IPaged
{
    private const int PageSize = 100;

    private readonly SignedIn signedIn;
    private readonly Guid id;
    private readonly List<PlaylistEntry> entries = [];
    private Playlist? playlist;
    private PlaylistProgress? place;
    private PlaylistPlayOrderItem? playRow;
    private int? nextOffset;
    private bool loadingMore;
    private HashSet<Guid> itemIds = [];
    private Dictionary<Guid, WatchState>? states;

    public PlaylistViewModel(SignedIn signedIn, PlaylistRoute route)
    {
        this.signedIn = signedIn;
        id = route.PlaylistId;
        Follow(signedIn.OnReach(ReachChanged));
        FollowLive(signedIn.Live, EventKind.Playlist, e => e.PlaylistId is null || e.PlaylistId == id);
        Follow(signedIn.Live.On(EventKind.Progress, e =>
        {
            if (e.PlaylistId is null || e.PlaylistId == id) Changed();
        }));
        Follow(signedIn.Live.On(EventKind.Watch_state, e =>
        {
            if (e.ItemId is null || itemIds.Contains(e.ItemId.Value)) Changed();
        }));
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

    /// <summary>"Play", or "Resume" while the profile is part of the way through it.</summary>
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

    /// <summary>"Nothing here yet." while it has no entries, else "".</summary>
    [ObservableProperty]
    public partial string EmptyNote { get; private set; } = "";

    /// <summary>More entries wait; <see cref="LoadMoreAsync"/> reads them.</summary>
    [ObservableProperty]
    public partial bool HasMore { get; private set; }

    /// <summary>A movies, TV or YouTube playlist whose watch step the server sends: Watched applies.</summary>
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
        var api = signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id];
        var favorite = signedIn.Api.Profiles[signedIn.ProfileId].Favorites[id].GetAsync(cancellationToken: cancel).OrNoneAsync();
        var read = await api.GetAsync(cancellationToken: cancel) ?? throw new InvalidOperationException("The server sent no playlist.");
        var want = Math.Max(PageSize, entries.Count);
        var loaded = new List<PlaylistEntry>();
        int? next = 0;
        while (next is { } at && loaded.Count < want)
        {
            var page = await api.Entries.GetAsync(q => { q.QueryParameters.Limit = PageSize; q.QueryParameters.Offset = at; }, cancel);
            loaded.AddRange(page?.Items ?? []);
            next = page?.NextOffset is { } n && n > at ? n : null;
        }
        var music = read.Kind == PlaylistKind.Music;
        var progress = music ? null : await ReadProgressAsync(cancel);
        var resumes = progress is { Status: not ContainerProgressStatus.Complete, Index: { } i, Count: { } c } && i < c;
        var count = read.ItemCount ?? 0;
        var index = resumes ? Math.Min(progress!.Index!.Value, Math.Max(0, count - 1)) : 0;
        var row = music || count == 0 ? null : await ReadPlayRowAsync(index, cancel);
        var marks = await ReadStatesAsync(loaded, cancel);
        IsFavorite = await favorite is not null;
        (playlist, place, playRow, states) = (read, resumes ? progress : null, row, marks);
        entries.Clear();
        entries.AddRange(loaded);
        nextOffset = next;
        Render(index);
    }

    private async Task<PlaylistProgress?> ReadProgressAsync(CancellationToken cancel)
    {
        try
        {
            return await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].Progress.GetAsync(cancellationToken: cancel);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    // Only a server that filters watch states by id is asked: the whole watch state is too much for a few bars.
    private async Task<Dictionary<Guid, WatchState>?> ReadStatesAsync(IEnumerable<PlaylistEntry> of, CancellationToken cancel)
    {
        if (!signedIn.Features.Has(ServerFeatures.WatchStateFilters)) return null;
        var ids = of.Where(e => e.Kind is PlaylistEntryKind.Movie or PlaylistEntryKind.Episode).Select(e => e.ItemId).OfType<Guid>().Distinct();
        try
        {
            var pages = await Task.WhenAll(ids.Chunk(100).Select(chunk => signedIn.Api.Profiles[signedIn.ProfileId].WatchState.GetAsync(q =>
            {
                q.QueryParameters.ItemIds = [.. chunk.Select(i => (Guid?)i)];
                q.QueryParameters.Limit = 100;
            }, cancel)));
            return pages.SelectMany(p => p?.Items ?? []).Where(s => s.ItemId is not null).GroupBy(s => s.ItemId!.Value).ToDictionary(g => g.Key, g => g.First());
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<PlaylistPlayOrderItem?> ReadPlayRowAsync(int index, CancellationToken cancel)
    {
        var page = await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].PlayOrder.GetAsync(
            q => { q.QueryParameters.Limit = 1; q.QueryParameters.Offset = index; }, cancel);
        return page?.Items?.FirstOrDefault();
    }

    private int PlayIndex => place is { Index: { } i } ? i : 0;

    private void Render(int index)
    {
        if (playlist is not { } p) return;
        var adult = signedIn.IsAdult();
        Name = p.Name ?? "";
        Summary = PlaylistText.Summary(p);
        SharedBy = PlaylistText.SharedBy(p);
        IsSmart = p.Smart == true;
        IsMusic = p.Kind == PlaylistKind.Music;
        HasImage = !string.IsNullOrEmpty(p.ImageUrl);
        Artwork = HasImage ? p.ImageUrl : string.IsNullOrEmpty(p.PosterUrl) ? null : p.PosterUrl;
        CanEditEntries = adult && p.Access is PlaylistAccess.Owner or PlaylistAccess.Write && !IsSmart;
        CanManage = adult && p.Access == PlaylistAccess.Owner;
        CanEditRules = CanManage && IsSmart;
        CanMarkWatched = !IsMusic && p.WatchStep is not null;
        WatchStep = p.WatchStep ?? WatchSteps.Unwatched;
        HasProgress = place is not null;
        PlayLabel = HasProgress ? "Resume" : "Play";
        CanPlay = IsMusic ? (p.ItemCount ?? 0) > 0 : playRow is not null;
        PlayItemId = IsMusic ? null : playRow?.ItemId;
        PlaySpan = playRow is { } r && !IsMusic ? $"{index + 1} of {p.ItemCount ?? 0} · {RowTitle(r)}" : null;
        itemIds = [.. entries.Select(e => e.ItemId).OfType<Guid>()];
        OnPropertyChanged(nameof(Kind));
        OnPropertyChanged(nameof(DeleteQuestion));
        RenderEntries();
        HasMore = nextOffset is not null;
        EmptyNote = entries.Count == 0 ? (IsSmart ? "No title matches the rules yet." : "Nothing here yet.") : "";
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
        return new EntryRow(entryId, (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), PlaylistText.EntryTitle(e), PlaylistText.EntryDetail(e),
            string.IsNullOrEmpty(art) ? null : art, shape, e.WatchStep ?? 0, Progress(e), place?.EntryId is { } current && current == entryId, route)
        {
            Add = AddOf(e),
        };
    }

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
        if (e.Kind is PlaylistEntryKind.Movie or PlaylistEntryKind.Episode && states is not null)
        {
            var length = e.DurationMs is > 0 and var ms ? ms : e.Item?.Metadata?.RuntimeMinutes * 60_000L ?? 0;
            return e.ItemId is { } item && states.TryGetValue(item, out var s) && s.PositionMs is > 0 and var at
                && (e.EditionId is null || s.EditionId == e.EditionId) && length > 0
                ? Math.Min(100, at * 100.0 / length)
                : 0;
        }
        return WatchSteps.IsPartial(e.WatchStep ?? 0) ? e.WatchStep!.Value : 0;
    }

    private static string RowTitle(PlaylistPlayOrderItem row) => row.Item is { } item ? Titles.Title(item) : row.Video?.Title ?? row.Song?.Title ?? "";

    /// <summary>Reads the next page of entries; does nothing while one is being read or none remain.</summary>
    Task IPaged.LoadMoreAsync() => LoadMoreAsync();

    public async Task LoadMoreAsync(CancellationToken cancel = default)
    {
        if (loadingMore || nextOffset is not { } at) return;
        loadingMore = true;
        try
        {
            var page = await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].Entries.GetAsync(
                q => { q.QueryParameters.Limit = PageSize; q.QueryParameters.Offset = at; }, cancel);
            entries.AddRange(page?.Items ?? []);
            nextOffset = page?.NextOffset is { } n && n > at ? n : null;
            itemIds = [.. entries.Select(e => e.ItemId).OfType<Guid>()];
            if (states is not null && await ReadStatesAsync(page?.Items ?? [], cancel) is { } more)
                foreach (var (item, state) in more) states[item] = state;
            RenderEntries();
            HasMore = nextOffset is not null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ActionError = Describe(e);
        }
        finally
        {
            loadingMore = false;
        }
    }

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
        var heads = (await ReadPlayOrderAsync()).Where(r => r.ItemId is not null && (r.Item is not null || r.Video is not null)).ToArray();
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
        if (await StartOfEntryAsync(entries[at], at) is { } start && await ReadPlayRowAsync(start, default) is { } play) PlayRow(play, start, null);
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

    // The entries before this one have played rows that add up to its start, when each entry's count is what plays now.
    private async Task<int?> StartOfEntryAsync(PlaylistEntry entry, int at)
    {
        var guess = entries.Take(at).Sum(e => e.ItemCount ?? 0);
        if ((entry.ItemCount ?? 0) == 0) return null;
        if ((await ReadPlayRowAsync(guess, default))?.EntryId == entry.Id) return guess;
        var rows = await ReadPlayOrderAsync();
        var found = rows.FindIndex(r => r.EntryId == entry.Id);
        return found < 0 ? null : found;
    }

    private Task<List<PlaylistPlayOrderItem>> ReadPlayOrderAsync() => Access.AllAsync(async offset =>
    {
        var page = await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].PlayOrder.GetAsync(
            q => { q.QueryParameters.Limit = 200; q.QueryParameters.Offset = offset; });
        return (page?.Items, page?.NextOffset);
    });

    private async Task PlayMusicAsync(Guid? fromEntry, bool shuffled)
    {
        var rows = await ReadPlayOrderAsync();
        var songs = rows.Where(r => r.Song is not null).ToList();
        var start = fromEntry is { } entry ? songs.FindIndex(r => r.EntryId == entry) : 0;
        if (songs.Count == 0 || start < 0) return;
        MusicPlayRequested?.Invoke(new MusicPlaylistPlay(id, Name, [.. songs.Select(r => r.Song!)], shuffled ? 0 : start, shuffled));
    }

    /// <summary>Plays from the first row, which it also makes the profile's place.</summary>
    [RelayCommand]
    private Task StartOverAsync() => Guarded(async () =>
    {
        if (await ReadPlayRowAsync(0, default) is not { ItemId: { } first } row) return;
        signedIn.Live.Hold(EventKind.Progress, id);
        await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].Progress.PutAsync(
            new ContainerProgressInput { Index = 0, ItemId = first, Restart = true });
        PlayRow(row, 0, 0);
    });

    /// <summary>Moves the place past the row it is on.</summary>
    [RelayCommand]
    private Task SkipToNextAsync() => Guarded(async () =>
    {
        if (place is not { Index: { } index } || playRow?.ItemId is not { } item) return;
        signedIn.Live.Hold(EventKind.Progress, id);
        await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].Progress.PutAsync(
            new ContainerProgressInput { Index = index, ItemId = item, Skip = true });
        await ReloadAsync();
    });

    [RelayCommand]
    private Task ClearProgressAsync() => Guarded(async () =>
    {
        signedIn.Live.Hold(EventKind.Progress, id);
        await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].Progress.DeleteAsync();
        await ReloadAsync();
    });

    /// <summary>Marks every row of its play order watched, or unwatched once all are; its place stays.</summary>
    [RelayCommand]
    private Task ToggleWatchedAsync() => Guarded(async () =>
    {
        await signedIn.Api.Profiles[signedIn.ProfileId].WatchState.Batch.PutAsync(
            new WatchStateBatchInput { ItemIds = [id], Watched = WatchSteps.Toggled(WatchStep) });
        await ReloadAsync();
    });

    [RelayCommand]
    private Task ToggleFavoriteAsync() => Guarded(async () =>
    {
        var on = !IsFavorite;
        if (on) await signedIn.Api.Profiles[signedIn.ProfileId].Favorites[id].PutAsync();
        else await signedIn.Api.Profiles[signedIn.ProfileId].Favorites[id].DeleteAsync();
        IsFavorite = on;
    });

    /// <summary>Removes the owner's image, so its first title's poster shows again.</summary>
    [RelayCommand]
    private Task RemoveImageAsync() => Guarded(async () =>
    {
        signedIn.Live.Hold(EventKind.Playlist, id);
        await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].Image.DeleteAsync();
        await ReloadAsync();
    });

    /// <summary>Takes the entry out of the playlist.</summary>
    [RelayCommand]
    private Task RemoveEntryAsync(EntryRow row) => Guarded(async () =>
    {
        signedIn.Live.Hold(EventKind.Playlist, id);
        await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].Entries[row.Id].DeleteAsync();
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
        await Guarded(async () =>
        {
            try
            {
                signedIn.Live.Hold(EventKind.Playlist, id);
                // The server needs the entry's own title named again with its new place.
                await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].Entries[row.Id].PutAsync(
                    new PlaylistEntryInput { ItemId = entry.ItemId, CollectionId = entry.CollectionId, EditionId = entry.EditionId, Position = toIndex });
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
            await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].PutAsync(
                new PlaylistInput { Name = Access.Truncate(name.Trim(), 100), Kind = kind }, cancellationToken: cancel);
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
        signedIn.Live.Hold(EventKind.Playlist, id);
        await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[id].DeleteAsync();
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
            ActionError = Describe(e);
            return false;
        }
    }
}
