using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Browse;

/// <summary>
/// A movie collection: its header and the profile's place in it, then its movies in release order a page
/// at a time in <see cref="PagedViewModel.Items"/>.
/// </summary>
public sealed partial class CollectionViewModel : PagedViewModel
{
    private readonly SignedIn signedIn;
    private readonly WatchReader reader;
    private readonly Guid collectionId;
    private PlayRequest? play;
    private CollectionProgress? progress;

    public CollectionViewModel(SignedIn signedIn, CollectionRoute route)
    {
        this.signedIn = signedIn;
        reader = new WatchReader(signedIn);
        collectionId = route.CollectionId;
        FollowLive(signedIn.Live, EventKind.Library, _ => true);
        Follow(signedIn.Live.On(EventKind.Watch_state, _ => Changed()));
        Follow(signedIn.Live.On(EventKind.Progress, _ => Changed()));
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

    [ObservableProperty]
    public partial int WatchStep { get; private set; }

    public string WatchedLabel => WatchSteps.ButtonLabel(WatchStep);

    [ObservableProperty]
    public partial bool IsFavorite { get; private set; }

    public string FavoriteLabel => IsFavorite ? "Unfavorite" : "Favorite";

    /// <summary>"Resume" while the current movie has a saved place, else "Play".</summary>
    [ObservableProperty]
    public partial string PlayLabel { get; private set; } = "Play";

    /// <summary>Where the profile is: "2 of 3 · The Two Towers"; "" with no place (or a finished run).</summary>
    [ObservableProperty]
    public partial string PlayLine { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanPlay { get; private set; }

    /// <summary>The movie Play plays, which a Watch Together here plays too; null without one.</summary>
    [ObservableProperty]
    public partial Guid? PlayItemId { get; private set; }

    /// <summary>Start over, Skip to next and Clear progress are offered: the profile has a place that is not finished.</summary>
    [ObservableProperty]
    public partial bool HasProgress { get; private set; }

    /// <summary>The card key (the movie's id) of the movie Play starts, to mark in the grid; null without one.</summary>
    [ObservableProperty]
    public partial string? CurrentKey { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    public string EmptyText => "No movies you can see.";

    partial void OnWatchStepChanged(int value) => OnPropertyChanged(nameof(WatchedLabel));

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteLabel));

    protected override void Reloading() => reader.Reset();

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var api = signedIn.Api;
        var profile = signedIn.ProfileId;
        var collection = await api.Collections[collectionId].GetAsync(cancellationToken: cancel) ?? throw new InvalidOperationException("The server sent no collection.");
        var progressT = api.Profiles[profile].Collections[collectionId].Progress.GetAsync(cancellationToken: cancel).OrNoneAsync();
        var favoriteT = api.Profiles[profile].Favorites[collectionId].GetAsync(cancellationToken: cancel).OrNoneAsync();
        var firstT = api.Collections[collectionId].Movies.GetAsync(q => q.QueryParameters.Limit = 1, cancel);
        await Task.WhenAll(progressT, favoriteT, firstT);
        var read = progressT.Result;
        var first = firstT.Result?.Items?.FirstOrDefault();
        var current = read is { Status: ContainerProgressStatus.Resuming or ContainerProgressStatus.Next, ItemId: { } itemId } ? itemId : (Guid?)null;
        var currentItem = current is { } c ? await api.Items[c].GetAsync(cancellationToken: cancel).OrNoneAsync() : null;
        var saved = current is { } s ? await api.Profiles[profile].WatchState[s].GetAsync(cancellationToken: cancel).OrNoneAsync() : null;

        progress = read;
        Name = collection.Name ?? "";
        Overview = collection.Overview;
        Poster = collection.PosterUrl;
        Backdrop = collection.BackdropUrl;
        Line = Words.Join(Words.Count(collection.MovieCount ?? 0, "movie"), collection.UnwatchedCount is > 0 and var n ? $"{n} unwatched" : null);
        WatchStep = collection.WatchStep ?? WatchSteps.Unwatched;
        IsFavorite = favoriteT.Result is not null;
        CurrentKey = current?.ToString();
        HasProgress = current is not null;
        var resumes = read?.Status == ContainerProgressStatus.Resuming && saved?.PositionMs is > 0;
        var target = current ?? first?.Id;
        play = target is { } t ? new PlayRequest(t) { CollectionId = collectionId, EditionId = resumes ? saved!.EditionId : null } : null;
        CanPlay = play is not null;
        PlayItemId = target;
        PlayLabel = resumes ? "Resume" : "Play";
        PlayLine = current is not null && currentItem is not null
            ? Words.Join($"{(read!.Index ?? 0) + 1} of {read.Count ?? collection.MovieCount ?? 0}", Titles.Title(currentItem))
            : "";
        await base.LoadAsync(cancel);
    }

    protected override async Task<(IReadOnlyList<Card> Cards, int? Next)> FetchAsync(int offset, CancellationToken cancel)
    {
        var page = await signedIn.Api.Collections[collectionId].Movies.GetAsync(q =>
        {
            q.QueryParameters.Limit = PageSize;
            q.QueryParameters.Offset = offset;
        }, cancel);
        var items = (page?.Items ?? []).Where(i => i.Id is not null).ToList();
        var marks = await reader.ReadAsync(items, cancel);
        return (items.Select(i => Cards.Item(i, marks)).OfType<Card>().ToList(), page?.NextOffset);
    }

    [RelayCommand]
    private void Play()
    {
        if (play is { } request) signedIn.Navigator.Go(new PlayerRoute(request));
    }

    /// <summary>Plays every movie with a file in a fresh random order, from the start of each.</summary>
    [RelayCommand]
    private async Task ShuffleAsync()
    {
        try
        {
            var movies = await Pages.AllAsync<Item>(async offset =>
            {
                var page = await signedIn.Api.Collections[collectionId].Movies.GetAsync(q =>
                {
                    q.QueryParameters.Limit = 200;
                    q.QueryParameters.Offset = offset;
                });
                return (page?.Items, page?.NextOffset);
            }, CancellationToken.None);
            var order = Shuffling.Order(movies.Where(m => m.Unavailable != true && m.Id is not null).Select(m => m.Id!.Value).ToList(), Random.Shared);
            if (order.Count > 0)
                signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(order[0]) { PositionMs = 0, Queue = order.Skip(1).ToList() }));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Notice = Describe(e);
        }
    }

    [RelayCommand]
    private Task ToggleWatchedAsync() =>
        WriteAsync(() => signedIn.Api.Profiles[signedIn.ProfileId].WatchState.Batch
            .PutAsync(new WatchStateBatchInput { ItemIds = [collectionId], Watched = WatchSteps.Toggled(WatchStep) }));

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        var on = !IsFavorite;
        try
        {
            if (on) await signedIn.Api.Profiles[signedIn.ProfileId].Favorites[collectionId].PutAsync();
            else await signedIn.Api.Profiles[signedIn.ProfileId].Favorites[collectionId].DeleteAsync();
            IsFavorite = on;
            Notice = null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Notice = Describe(e);
        }
    }

    /// <summary>Begins a new run at the first movie.</summary>
    [RelayCommand]
    private Task StartOverProgressAsync() => Move(first: true, skip: false);

    /// <summary>Moves past the current movie.</summary>
    [RelayCommand]
    private Task SkipToNextAsync() => Move(first: false, skip: true);

    [RelayCommand]
    private Task ClearProgressAsync() =>
        WriteAsync(() => signedIn.Api.Profiles[signedIn.ProfileId].Collections[collectionId].Progress.DeleteAsync());

    private Task Move(bool first, bool skip) =>
        WriteAsync(async () =>
        {
            var api = signedIn.Api;
            var row = first
                ? (index: 0, id: (await api.Collections[collectionId].Movies.GetAsync(q => q.QueryParameters.Limit = 1))?.Items?.FirstOrDefault()?.Id)
                : (index: progress?.Index ?? 0, id: progress?.ItemId);
            if (row.id is not { } itemId) return;
            await api.Profiles[signedIn.ProfileId].Collections[collectionId].Progress
                .PutAsync(new ContainerProgressInput { Index = row.index, ItemId = itemId, Restart = first ? true : null, Skip = skip ? true : null });
        });

    private async Task WriteAsync(Func<Task> write)
    {
        try
        {
            await write();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Notice = Describe(e);
            return;
        }
        Notice = null;
        await ReloadAsync();
    }
}
