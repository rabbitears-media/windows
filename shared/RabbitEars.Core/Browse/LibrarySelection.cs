using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>What a selection holds, which decides the actions it offers.</summary>
public enum SelectKind { Movie, Show, Channel, Video, Album, Artist, Song }

/// <summary>A screen's whole listing as filtered now: what is loaded, whether that is all of it, and how to read the rest.</summary>
public sealed record SelectionSource(Func<IReadOnlyList<Guid>> Ids, Func<bool> Complete, Func<CancellationToken, Task> Load)
{
    /// <summary>A listing held whole.</summary>
    public static SelectionSource Held(Func<IReadOnlyList<Guid>> ids) => new(ids, () => true, _ => Task.CompletedTask);

    /// <summary>A grid read a page at a time.</summary>
    public static SelectionSource Of(PagedViewModel paged) =>
        new(() => [.. paged.Items.Select(Id)], () => !paged.HasMore, paged.LoadAllAsync);

    internal static SelectionSource Of<TRow>(PagedList<TRow> list, Func<TRow, Guid> id) =>
        new(() => [.. list.Items.Select(id)], () => !list.HasMore, list.LoadAllAsync);

    /// <summary>The id a card of a library, album, artist, video or channel stands for.</summary>
    public static Guid Id(Card card) => Guid.Parse(card.Key);
}

/// <summary>
/// Selection mode over a library grid or list: which of its items are picked, and the actions the
/// picks allow this profile, each queued as one write over the picks in the order the list shows
/// them. Select all reads the pages not yet loaded first. A screen says what its list holds with
/// <see cref="Use"/>; changing the kind, or <see cref="End"/>, clears the picks.
/// </summary>
public sealed partial class LibrarySelection(SignedIn signedIn) : ObservableObject
{
    private readonly HashSet<Guid> picked = [];
    private SelectKind? kind;
    private SelectionSource? source;
    private CancellationTokenSource? gather;

    /// <summary>Selecting: the grid shows its picks and the bar its actions.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Offers))]
    public partial bool Active { get; private set; }

    public int Count => picked.Count;

    /// <summary>Select all is reading pages.</summary>
    [ObservableProperty]
    public partial bool Gathering { get; private set; }

    public IReadOnlySet<Guid> Picked => picked;

    /// <summary>Whether Select is offered: never while selecting, and only where this profile has an action for the kind.</summary>
    public bool Offers => !Active && kind is { } k && (Watches(k) || Adult);

    public bool OffersWatch => kind is { } k && Watches(k);

    /// <summary>For marks who a movie, show or channel is for, as an adult's.</summary>
    public bool OffersFor => Adult && kind is SelectKind.Movie or SelectKind.Show or SelectKind.Channel;

    /// <summary>Add to playlist and Add to station, as an adult's.</summary>
    public bool OffersAdd => Adult && kind is not null;

    public IReadOnlyList<ForChoice> ForChoices => ForChoice.Channels;

    /// <summary>Every picked item, when the listing is all read and every item of it is picked.</summary>
    public bool AllPicked => source is { } s && s.Complete() && s.Ids() is { Count: > 0 } ids && ids.All(picked.Contains);

    /// <summary>What Add to playlist and Add to station add: the picks in list order; null with none or no kind.</summary>
    public AddTarget? Adds => kind is { } k && Ordered() is { Count: > 0 } ids ? new(PlaylistOf(k), ItemIds: ids) : null;

    private bool Adult => signedIn.IsAdult();

    /// <summary>What the screen's list holds now, and how to read it whole; a kind other than the last ends selecting.</summary>
    public void Use(SelectKind? now, SelectionSource listing)
    {
        source = listing;
        if (kind == now) return;
        End();
        kind = now;
        OnPropertyChanged(nameof(Offers));
        OnPropertyChanged(nameof(OffersWatch));
        OnPropertyChanged(nameof(OffersFor));
        OnPropertyChanged(nameof(OffersAdd));
    }

    public void Begin()
    {
        if (kind is not null) Active = true;
    }

    public void End()
    {
        gather?.Cancel();
        gather = null;
        Gathering = false;
        Active = false;
        Clear();
    }

    public void Add(IEnumerable<Guid> ids)
    {
        picked.UnionWith(ids);
        Changed();
    }

    public void Remove(IEnumerable<Guid> ids)
    {
        picked.ExceptWith(ids);
        Changed();
    }

    /// <summary>
    /// Picks the whole listing, reading the pages not yet loaded first; with it all picked, clears
    /// the picks and stays selecting. A page that fails picks nothing: the answer says why. Ending
    /// the selection cancels the reading.
    /// </summary>
    public async Task<string?> ToggleAllAsync()
    {
        if (Gathering || source is not { } listing) return null;
        if (AllPicked)
        {
            Clear();
            return null;
        }
        var mine = gather = new CancellationTokenSource();
        Gathering = true;
        try
        {
            await listing.Load(mine.Token);
            // The listing now, which a filter changed meanwhile has made another, unread one.
            if (!mine.IsCancellationRequested && source is { } now && now.Complete()) Add(now.Ids());
            return null;
        }
        catch (OperationCanceledException) when (mine.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception e)
        {
            return ScreenViewModel.Describe(e);
        }
        finally
        {
            if (ReferenceEquals(gather, mine))
            {
                gather = null;
                Gathering = false;
            }
            mine.Dispose();
        }
    }

    /// <summary>Marks the picks watched or unwatched, a show as each episode and a channel as each video; a notice says why not. Selecting ends once it is queued.</summary>
    public Task<string?> MarkWatchedAsync(bool watched) => Act(() => signedIn.Sync.Queue.PutWatchStatesAsync(watched, Ordered(), signedIn.ProfileId));

    /// <summary>Marks who the picks are for.</summary>
    public Task<string?> MarkForAsync(Audience audience) => Act(async () =>
    {
        foreach (var id in Ordered()) await signedIn.Sync.Queue.SetAudienceAsync(audience, id, signedIn.ProfileId);
    });

    private async Task<string?> Act(Func<Task> write)
    {
        if (picked.Count == 0) return null;
        try
        {
            await write();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return e is WatchRefusalException ? e.Message : ScreenViewModel.Describe(e);
        }
        End();
        return null;
    }

    private List<Guid> Ordered() => source?.Ids().Where(picked.Contains).ToList() ?? [];

    private void Clear()
    {
        picked.Clear();
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(Picked));
        OnPropertyChanged(nameof(AllPicked));
        OnPropertyChanged(nameof(Adds));
    }

    private static bool Watches(SelectKind kind) => kind is SelectKind.Movie or SelectKind.Show or SelectKind.Channel or SelectKind.Video;

    private static PlaylistKind PlaylistOf(SelectKind kind) => kind switch
    {
        SelectKind.Movie => PlaylistKind.Movies,
        SelectKind.Show => PlaylistKind.Tv,
        SelectKind.Channel or SelectKind.Video => PlaylistKind.Youtube,
        _ => PlaylistKind.Music,
    };
}
