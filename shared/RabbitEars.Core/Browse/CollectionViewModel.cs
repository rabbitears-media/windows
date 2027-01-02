using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>One movie of a collection as its page lists it: numbered, the current one marked; choosing it plays the collection from it.</summary>
public sealed record CollectionRow(Card Card, int Number, bool Current, bool Unavailable, PlayRequest Play)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Card.ToString();
}

/// <summary>
/// A movie collection read from the replica: its header and the profile's place in it, then every
/// movie of it the profile browses, in release order. The place is the server's while it answers,
/// else the replica's anchor. It reads again on a library or household change, and on a watch,
/// progress or star change naming it or its movies; its writes are queued.
/// </summary>
public sealed partial class CollectionViewModel : PagedViewModel
{
    private readonly SignedIn signedIn;
    private readonly Guid collectionId;
    private List<Item> movies = [];
    private PlayRequest? play;
    private CollectionProgress? progress;

    public CollectionViewModel(SignedIn signedIn, CollectionRoute route)
    {
        this.signedIn = signedIn;
        collectionId = route.CollectionId;
        var replica = signedIn.Sync.Replica;
        FollowReplica(replica, ReplicaGroup.Library);
        FollowReplica(replica, ReplicaGroup.Household);
        FollowReplica(replica, ReplicaGroup.Favorites, c => c.Ids?.Contains(collectionId) != false);
        FollowReplica(replica, ReplicaGroup.Progress, c => c.Ids?.Contains(collectionId) != false);
        FollowReplica(replica, ReplicaGroup.Watched, c => c.Ids?.Overlaps(movies.Select(m => m.Id!.Value)) != false);
        Follow(signedIn.OnReach(PlaysChanged));
    }

    /// <summary>The collection's id, as Add to playlist takes it.</summary>
    public Guid CollectionId => collectionId;

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    public partial string? Overview { get; private set; }

    [ObservableProperty]
    public partial string? Poster { get; private set; }

    [ObservableProperty]
    public partial string? Backdrop { get; private set; }

    /// <summary>"3 movies"; with some left, "3 movies · 2 unwatched".</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = "";

    /// <summary>"3 movies", as the header's line says it.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial int WatchStep { get; private set; }

    public string WatchedLabel => WatchSteps.ButtonLabel(WatchStep);

    [ObservableProperty]
    public partial bool IsFavorite { get; private set; }

    public string FavoriteLabel => IsFavorite ? "Unfavorite" : "Favorite";

    /// <summary>"Resume" while the current movie has a saved place, else "Play".</summary>
    [ObservableProperty]
    public partial string PlayLabel { get; private set; } = "Play";

    /// <summary>"Resume" while the profile has a place that is not finished, else "Play".</summary>
    [ObservableProperty]
    public partial string StartLabel { get; private set; } = "Play";

    /// <summary>The movie Play starts, beside it: "2 of 3 · The Two Towers"; "" with no movies.</summary>
    [ObservableProperty]
    public partial string Span { get; private set; } = "";

    /// <summary>Shuffle is offered: some movie has a file.</summary>
    [ObservableProperty]
    public partial bool OffersShuffle { get; private set; }

    /// <summary>Where the profile is: "2 of 3 · The Two Towers"; "" with no place (or a finished run).</summary>
    [ObservableProperty]
    public partial string PlayLine { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanPlay { get; private set; }

    /// <summary>The movie Play plays, which a Watch Together here plays too; null without one.</summary>
    [ObservableProperty]
    public partial Guid? PlayItemId { get; private set; }

    /// <summary>Play can start now: off while what it plays needs a server that doesn't answer.</summary>
    public bool PlaysNow => PlayItemId is not { } item || signedIn.Plays(item);

    partial void OnPlayItemIdChanged(Guid? value) => PlaysChanged();

    private void PlaysChanged()
    {
        OnPropertyChanged(nameof(PlaysNow));
        PlayCommand.NotifyCanExecuteChanged();
    }

    /// <summary>"Dismiss" where the server has runs, else "Clear progress": what ends the profile's place in it.</summary>
    public string ClearLabel => signedIn.Features.Has(ServerFeatures.ShowRuns) ? "Dismiss" : "Clear progress";

    /// <summary>Start over, Skip to next and Clear progress (Dismiss, with runs) are offered: the profile has a place that is not finished.</summary>
    [ObservableProperty]
    public partial bool HasProgress { get; private set; }

    /// <summary>The card key (the movie's id) of the movie Play starts, to mark in the grid; null without one.</summary>
    [ObservableProperty]
    public partial string? CurrentKey { get; private set; }

    /// <summary>Every movie of it the profile browses, in order, as <see cref="PagedViewModel.Items"/> holds their cards.</summary>
    public ObservableCollection<CollectionRow> Rows { get; } = [];

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    public string EmptyText => "No movies in this collection yet.";

    partial void OnWatchStepChanged(int value) => OnPropertyChanged(nameof(WatchedLabel));

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteLabel));

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        var replica = signedIn.Sync.Replica;
        var (collection, read, starred, done) = await replica.ReadAsync(db =>
        {
            var movies = CatalogRows.CollectionMovies(db, profile, collectionId);
            return (CatalogRows.Collections(db, profile, collectionId).SingleOrDefault(), movies, CatalogRows.IsFavorite(db, profile, collectionId),
                ReplicaRows.WatchStates(db, profile, movies.Select(m => m.Id!.Value).ToList()).Where(w => w.Watched == true).Select(w => w.ItemId!.Value).ToHashSet());
        });
        // One the profile does not browse is not found, as the server answers it.
        if (collection is null) throw new ApiFailure(404, "not_found", "Not available.");
        var ids = read.Select(m => m.Id!.Value).ToList();
        var place = await PlaceAsync(ids, cancel);
        var current = place is { Status: ContainerProgressStatus.Resuming or ContainerProgressStatus.Next, ItemId: { } itemId } ? itemId : (Guid?)null;
        var saved = current is { } c ? await replica.ReadAsync(db => ReplicaRows.WatchStates(db, profile, [c]).FirstOrDefault()) : null;
        cancel.ThrowIfCancellationRequested();

        (movies, progress) = (read, place);
        Name = collection.Name ?? "";
        Overview = collection.Overview;
        Poster = collection.PosterUrl;
        Backdrop = collection.BackdropUrl;
        Summary = Words.Count(collection.MovieCount ?? 0, "movie");
        Line = Words.Join(Summary, collection.UnwatchedCount is > 0 and var n ? $"{n} unwatched" : null);
        WatchStep = collection.WatchStep ?? WatchSteps.Unwatched;
        IsFavorite = starred;
        CurrentKey = current?.ToString();
        HasProgress = current is not null;
        var resumes = place?.Status == ContainerProgressStatus.Resuming && saved?.PositionMs is > 0;
        // On a server with runs, with none active a partly watched collection plays its first unwatched movie.
        var runs = signedIn.Features.Has(ServerFeatures.ShowRuns);
        var first = runs && done.Count > 0 && done.Count < ids.Count ? ids.FirstOrDefault(m => !done.Contains(m)) : ids.FirstOrDefault();
        var target = current ?? (first == Guid.Empty ? (Guid?)null : first);
        play = target is { } t ? new PlayRequest(t) { CollectionId = collectionId, EditionId = resumes ? saved!.EditionId : null } : null;
        CanPlay = play is not null;
        PlayItemId = target;
        PlayLabel = runs ? RunWords.Of(current is not null, ids.Count, done.Count) : resumes ? "Resume" : "Play";
        StartLabel = runs ? PlayLabel : current is null ? "Play" : "Resume";
        var at = Math.Max(0, ids.IndexOf(target ?? Guid.Empty));
        Span = ids.Count > 0 ? $"{at + 1} of {ids.Count} · {Titles.Title(read[at])}" : "";
        OffersShuffle = read.Any(m => m.Unavailable != true);
        PlayLine = current is not null && read.FirstOrDefault(m => m.Id == current) is { } currentMovie
            ? Words.Join($"{(place!.Index ?? 0) + 1} of {place.Count ?? ids.Count}", Titles.Title(currentMovie))
            : "";
        await base.LoadAsync(cancel);
    }

    /// <summary>
    /// The server's place while it answers with a status this build knows; none where it has none;
    /// else, offline or unknown, the replica's anchor.
    /// </summary>
    private async Task<CollectionProgress?> PlaceAsync(IReadOnlyList<Guid> ids, CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        try
        {
            if (await signedIn.Api.Profiles[profile].Collections[collectionId].Progress.GetAsync(cancellationToken: cancel) is { Status: not null } answer)
                return answer;
        }
        catch (ApiFailure f) when (f.NotFound)
        {
            return null;
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
        }
        return await signedIn.Sync.Replica.ReadAsync(db => CatalogRows.CollectionPlace(db, profile, collectionId, ids));
    }

    protected override async Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel)
    {
        var profile = signedIn.ProfileId;
        var marks = await signedIn.Sync.Replica.ReadAsync(db => ReplicaMarks.Read(db, profile, movies));
        var rows = new List<CollectionRow>();
        foreach (var (movie, at) in movies.Select((m, at) => (m, at)))
        {
            if (Cards.Item(movie, marks) is not { } card) continue;
            var current = card.Key == CurrentKey && play is not null;
            rows.Add(new CollectionRow(card, at + 1, current, movie.Unavailable == true,
                current ? play! : new PlayRequest(movie.Id!.Value) { CollectionId = collectionId }));
        }
        cancel.ThrowIfCancellationRequested();
        Rows.Patch(rows, r => r.Card.Key);
        return (rows.Select(r => r.Card).ToList(), null);
    }

    /// <summary>A row plays the collection from its movie, and so does Play in its menu.</summary>
    public override bool Plays(Card card) => Rows.Any(r => r.Card.Key == card.Key);

    public override void PlayChosen(Card card)
    {
        if (Rows.FirstOrDefault(r => r.Card.Key == card.Key) is { } row) PlayRow(row);
    }

    [RelayCommand]
    private void PlayRow(CollectionRow row)
    {
        if (!row.Unavailable && signedIn.Plays(row.Play.ItemId)) signedIn.Navigator.Go(new PlayerRoute(row.Play));
    }

    [RelayCommand(CanExecute = nameof(PlaysNow))]
    private void Play()
    {
        if (play is { } request && PlaysNow) signedIn.Navigator.Go(new PlayerRoute(request));
    }

    /// <summary>Plays every movie with a file in a fresh random order, from the start of each; offline, only those on the device.</summary>
    [RelayCommand]
    private void Shuffle()
    {
        var order = Shuffling.Order(movies.Where(m => m.Unavailable != true).Select(m => m.Id!.Value).Where(signedIn.Plays).ToList(), Random.Shared);
        if (order.Count > 0)
            signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(order[0]) { PositionMs = 0, Queue = order.Skip(1).ToList() }));
    }

    /// <summary>Marks every movie of it the profile browses watched, or unwatched once all are.</summary>
    [RelayCommand]
    private Task ToggleWatchedAsync() =>
        WriteAsync(q => q.PutWatchStatesAsync(WatchSteps.Toggled(WatchStep), [.. movies.Select(m => m.Id!.Value)], signedIn.ProfileId));

    [RelayCommand]
    private Task ToggleFavoriteAsync() =>
        WriteAsync(q => IsFavorite ? q.DeleteFavoriteAsync(collectionId, signedIn.ProfileId) : q.PutFavoriteAsync(collectionId, signedIn.ProfileId));

    /// <summary>Begins a new run at the first movie.</summary>
    [RelayCommand]
    private Task StartOverProgressAsync() =>
        movies.FirstOrDefault()?.Id is { } first
            ? WriteAsync(q => q.MoveCollectionProgressAsync(signedIn.ProfileId, collectionId, 0, first, restart: true))
            : Task.CompletedTask;

    /// <summary>Moves past the current movie, to the next or, after the last, to the end of the run.</summary>
    [RelayCommand]
    private Task SkipToNextAsync()
    {
        if (progress is not { ItemId: { } itemId } place) return Task.CompletedTask;
        var index = place.Index ?? 0;
        var next = movies.ElementAtOrDefault(index + 1)?.Id;
        return WriteAsync(q => q.MoveCollectionProgressAsync(signedIn.ProfileId, collectionId, index, itemId, skip: true,
            landing: next is { } n ? (index + 1, n) : null));
    }

    [RelayCommand]
    private Task ClearProgressAsync() => WriteAsync(q => q.ClearCollectionProgressAsync(signedIn.ProfileId, collectionId));

    /// <summary>Queues a write, which the replica applies at once and this screen then reads back.</summary>
    private async Task WriteAsync(Func<ActionQueue, Task> write)
    {
        try
        {
            await write(signedIn.Sync.Queue);
            Notice = null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Notice = e is WatchRefusalException ? e.Message : Describe(e);
        }
    }
}
