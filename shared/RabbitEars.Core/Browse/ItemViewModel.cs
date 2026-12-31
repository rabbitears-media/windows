using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Browse;

/// <summary>What an item's page is of.</summary>
public enum DetailKind { Movie, Show, Season, Episode }

/// <summary>One edition of a movie to pick from; <see cref="Line"/> is its length and best quality.</summary>
public sealed record EditionChoice(Guid Id, string Name, string? Line);

/// <summary>One audio track of the file Play starts; <see cref="Label"/> is "English · 5.1".</summary>
public sealed record AudioChoice(Guid Id, string Label);

/// <summary>One episode of a season, as its list draws it; <see cref="Play"/> is what choosing Play on it starts.</summary>
public sealed record EpisodeRow(
    Guid Id,
    string Code,
    string Title,
    string? Overview,
    string Line,
    string? Artwork,
    int WatchStep,
    bool Unavailable,
    Route Route,
    PlayRequest Play);

/// <summary>Who a title is for, as the For menu offers it; null is By rating (the mark cleared).</summary>
public sealed record ForChoice(Audience? Audience, string Name);

/// <summary>
/// A movie, show, season or episode: <see cref="Kind"/> says which, and each part of the page that
/// does not apply to it is empty (<see cref="Seasons"/> of a show, <see cref="Episodes"/> of a season).
/// A watch change to what the page shows reads it again in place.
/// </summary>
public sealed partial class ItemViewModel : ScreenViewModel
{
    private static readonly ForChoice[] ForChoices =
    [
        new(null, "By rating"), new(Audience.Adults, "Adults"), new(Audience.Everyone, "Everyone"), new(Audience.Kids, "Kids"),
    ];

    private readonly SignedIn signedIn;
    private readonly WatchReader reader;
    private readonly Guid id;
    private HashSet<Guid> watching = [];
    private Item? item;
    private WatchState? state;
    private Item? targetItem;
    private WatchState? targetState;
    private PlayRequest? play;
    private PlayRequest? startOver;
    private List<Guid> seasonIds = [];
    private List<Item> episodeItems = [];
    private List<MediaFile> files = [];
    private Guid? audioPick;
    private Guid? defaultEdition;
    private bool showingAudio;
    private bool loaded;

    public ItemViewModel(SignedIn signedIn, ItemRoute route)
    {
        this.signedIn = signedIn;
        reader = new WatchReader(signedIn);
        id = route.ItemId;
        FollowLive(signedIn.Live, EventKind.Watch_state, e => !loaded || e.ItemId is not { } changed || watching.Contains(changed));
        Follow(signedIn.Live.On(EventKind.Library, _ => Changed()));
    }

    /// <summary>The item's id, as Add to playlist takes it.</summary>
    public Guid ItemId => id;

    [ObservableProperty]
    public partial DetailKind Kind { get; private set; }

    /// <summary>The page's heading: a movie's or show's title, a season's "Season 2", an episode's own title (its code for an untitled one).</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>A line above the heading: a season's show, an episode's "Show · S1 E5"; null for a movie or show.</summary>
    [ObservableProperty]
    public partial string? Eyebrow { get; private set; }

    /// <summary>"1h 54m · 2024 · PG-13 · Drama": the facts under the heading.</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = "";

    [ObservableProperty]
    public partial string? Overview { get; private set; }

    [ObservableProperty]
    public partial string? Poster { get; private set; }

    [ObservableProperty]
    public partial string? Backdrop { get; private set; }

    /// <summary>0 to 100 as <see cref="WatchSteps"/> counts it, of this title or of everything in this show or season.</summary>
    [ObservableProperty]
    public partial int WatchStep { get; private set; }

    /// <summary>"Mark as Watched" or "Mark as Unwatched".</summary>
    public string WatchedLabel => WatchSteps.ButtonLabel(WatchStep);

    [ObservableProperty]
    public partial bool IsFavorite { get; private set; }

    public string FavoriteLabel => IsFavorite ? "Unfavorite" : "Favorite";

    /// <summary>A movie or episode with no file on disk; Play is off for it.</summary>
    [ObservableProperty]
    public partial bool IsUnavailable { get; private set; }

    /// <summary>Why the last action failed; null after one that works.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    // Playing.

    [ObservableProperty]
    public partial bool CanPlay { get; private set; }

    /// <summary>"Resume" while what Play starts has a saved place, else "Play".</summary>
    [ObservableProperty]
    public partial string PlayLabel { get; private set; } = "Play";

    /// <summary>What Play starts: "S2 E4 · Woe’s Hollow · 23m left" for an episode, "1h 12m left" for a movie in progress; "" for neither.</summary>
    [ObservableProperty]
    public partial string PlayLine { get; private set; } = "";

    /// <summary>Whether Start over is offered: what Play starts is in progress.</summary>
    [ObservableProperty]
    public partial bool CanStartOver { get; private set; }

    /// <summary>Whether Dismiss is offered: a movie or episode with a saved place.</summary>
    [ObservableProperty]
    public partial bool CanDismiss { get; private set; }

    /// <summary>Whether Shuffle is offered: a show or season with an episode to play.</summary>
    [ObservableProperty]
    public partial bool CanShuffle { get; private set; }

    /// <summary>A show's or season's episode Play starts: the one in progress, else the next to watch.</summary>
    [ObservableProperty]
    public partial EpisodeRow? NextUp { get; private set; }

    // Editions.

    public ObservableCollection<EditionChoice> Editions { get; } = [];

    /// <summary>The edition Play starts; a pick of <see cref="Editions"/>. Null for a title with one.</summary>
    [ObservableProperty]
    public partial EditionChoice? SelectedEdition { get; set; }

    public bool HasEditions => Editions.Count > 1;

    // Audio.

    /// <summary>The audio tracks of the file Play starts (the chosen edition's first copy, else the item's first file); empty with fewer than two.</summary>
    public ObservableCollection<AudioChoice> AudioTracks { get; } = [];

    /// <summary>The track Audio shows: the pick, else the file's default. Setting it picks the track Play and Start over send.</summary>
    [ObservableProperty]
    public partial AudioChoice? SelectedAudio { get; set; }

    /// <summary>Whether Audio is offered: a movie's or episode's file with more than one audio track.</summary>
    public bool HasAudioChoices => AudioTracks.Count > 1;

    // Contents.

    public ObservableCollection<Card> Seasons { get; } = [];

    public ObservableCollection<EpisodeRow> Episodes { get; } = [];

    public ObservableCollection<Card> Cast { get; } = [];

    /// <summary>Directors, writers and the like; a person who has several jobs shows once with all of them.</summary>
    public ObservableCollection<Card> Crew { get; } = [];

    /// <summary>The movie's collections, each with its other films; See all opens the collection.</summary>
    public ObservableCollection<HomeShelf> RelatedShelves { get; } = [];

    /// <summary>The occasions in season that include this title, each with some of its other members; See all opens the occasion.</summary>
    public ObservableCollection<HomeShelf> OccasionShelves { get; } = [];

    /// <summary>A movie's or episode's neighbors, as its Previous and Next film or episode.</summary>
    [ObservableProperty]
    public partial Card? Previous { get; private set; }

    [ObservableProperty]
    public partial Card? Next { get; private set; }

    public string PreviousLabel => Kind == DetailKind.Episode ? "Previous episode" : "Previous film";

    public string NextLabel => Kind == DetailKind.Episode ? "Next episode" : "Next film";

    // Going elsewhere, and For.

    public bool CanGoToShow => Kind is DetailKind.Season or DetailKind.Episode && item?.ShowId is not null;

    public bool CanGoToSeason => Kind == DetailKind.Episode && item?.ParentId is not null;

    /// <summary>Whether For is offered: an adult profile, on a movie or show.</summary>
    public bool CanSetFor => Kind is DetailKind.Movie or DetailKind.Show && signedIn.Profile.Kind == AccountKind.Adult;

    public IReadOnlyList<ForChoice> ForOptions => ForChoices;

    /// <summary>The mark an adult set; null when the rating decides.</summary>
    [ObservableProperty]
    public partial Audience? ForSetting { get; private set; }

    /// <summary>Who the title is for as shown: "Adults", "Everyone" or "Kids"; null for a season or episode.</summary>
    [ObservableProperty]
    public partial string? ForName { get; private set; }

    /// <summary>The audio pick a Watch Together start carries: none while another edition than the default is chosen, as the shared start plays the default.</summary>
    public Guid? TogetherAudioTrackId => SelectedEdition is { } e && e.Id != defaultEdition ? null : audioPick;

    partial void OnSelectedEditionChanged(EditionChoice? value)
    {
        if (!loaded) return;
        // A pick names a track of one edition's file.
        audioPick = null;
        ShowAudio();
        Refresh();
    }

    partial void OnSelectedAudioChanged(AudioChoice? value)
    {
        if (showingAudio) return;
        audioPick = value?.Id;
        Refresh();
    }

    partial void OnWatchStepChanged(int value) => OnPropertyChanged(nameof(WatchedLabel));

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteLabel));

    [RelayCommand]
    private void Play()
    {
        if (play is { } request) signedIn.Navigator.Go(new PlayerRoute(request));
    }

    [RelayCommand]
    private void StartOver()
    {
        if (startOver is { } request) signedIn.Navigator.Go(new PlayerRoute(request));
    }

    [RelayCommand]
    private void PlayEpisode(EpisodeRow row) => signedIn.Navigator.Go(new PlayerRoute(row.Play));

    /// <summary>Plays every episode with a file in a fresh random order, from the start of each.</summary>
    [RelayCommand]
    private async Task ShuffleAsync()
    {
        try
        {
            var episodes = Kind == DetailKind.Show ? await ShowEpisodesAsync(CancellationToken.None) : episodeItems;
            var order = Shuffling.Order(episodes.Where(e => e.Unavailable != true && e.Id is not null).Select(e => e.Id!.Value).ToList(), Random.Shared);
            if (order.Count == 0) return;
            signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(order[0]) { PositionMs = 0, Queue = order.Skip(1).ToList() }));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Notice = Describe(e);
        }
    }

    [RelayCommand]
    private Task ToggleWatchedAsync() =>
        WriteAsync(async () =>
        {
            var watched = WatchSteps.Toggled(WatchStep);
            if (Kind is DetailKind.Movie or DetailKind.Episode)
                await signedIn.Api.Profiles[signedIn.ProfileId].WatchState[id].PutAsync(new WatchStateInput { Watched = watched, PositionMs = 0 });
            else
                await signedIn.Api.Profiles[signedIn.ProfileId].WatchState.Batch.PutAsync(new WatchStateBatchInput { ItemIds = [id], Watched = watched });
        }, hold: true);

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        var on = !IsFavorite;
        try
        {
            if (on) await signedIn.Api.Profiles[signedIn.ProfileId].Favorites[id].PutAsync();
            else await signedIn.Api.Profiles[signedIn.ProfileId].Favorites[id].DeleteAsync();
            IsFavorite = on;
            Notice = null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Notice = Describe(e);
        }
    }

    /// <summary>Takes a movie or episode out of Continue watching, keeping whether it was watched.</summary>
    [RelayCommand]
    private Task DismissAsync() =>
        WriteAsync(() => signedIn.Api.Profiles[signedIn.ProfileId].WatchState[id].Position.DeleteAsync(), hold: true);

    [RelayCommand]
    private Task SetForAsync(ForChoice choice) =>
        WriteAsync(() => choice.Audience is { } audience
            ? signedIn.Api.Items[id].Audience.PutAsync(new AudienceInput { Audience = audience })
            : signedIn.Api.Items[id].Audience.DeleteAsync(), hold: false);

    [RelayCommand]
    private void GoToShow()
    {
        if (CanGoToShow) signedIn.Navigator.Go(new ItemRoute(item!.ShowId!.Value));
    }

    [RelayCommand]
    private void GoToSeason()
    {
        if (CanGoToSeason) signedIn.Navigator.Go(new ItemRoute(item!.ParentId!.Value));
    }

    private async Task WriteAsync(Func<Task> write, bool hold)
    {
        if (hold) signedIn.Live.Hold(EventKind.Watch_state, id);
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

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var api = signedIn.Api;
        var profile = signedIn.ProfileId;
        var read = await api.Items[id].GetAsync(cancellationToken: cancel) ?? throw new InvalidOperationException("The server sent no item.");
        var kind = read.Kind switch
        {
            ItemKind.Movie => DetailKind.Movie,
            ItemKind.Show => DetailKind.Show,
            ItemKind.Season => DetailKind.Season,
            ItemKind.Episode => DetailKind.Episode,
            _ => throw new InvalidOperationException("This is not a movie, show, season or episode."),
        };
        var title = kind is DetailKind.Movie or DetailKind.Episode;
        var showId = kind == DetailKind.Show ? id : read.ShowId;
        var today = Pages.Today(signedIn);

        reader.Reset();
        var showT = kind is DetailKind.Season or DetailKind.Episode && showId is { } sid ? api.Items[sid].GetAsync(cancellationToken: cancel).OrNoneAsync() : Task.FromResult<Item?>(null);
        var stateT = title ? api.Profiles[profile].WatchState[id].GetAsync(cancellationToken: cancel).OrNoneAsync() : Task.FromResult<WatchState?>(null);
        var progressT = showId is { } pid ? api.Profiles[profile].ShowProgress[pid].GetAsync(cancellationToken: cancel).OrNoneAsync() : Task.FromResult<ShowProgress?>(null);
        var favoriteT = api.Profiles[profile].Favorites[id].GetAsync(cancellationToken: cancel).OrNoneAsync();
        var creditsT = kind != DetailKind.Season ? api.Items[id].Credits.GetAsync(cancellationToken: cancel).OrNoneAsync() : Task.FromResult<ItemCredits?>(null);
        var relatedT = title ? api.Items[id].Related.GetAsync(cancellationToken: cancel).OrNoneAsync() : Task.FromResult<ItemRelated?>(null);
        var occasionsT = kind is DetailKind.Movie or DetailKind.Show
            ? api.Profiles[profile].Occasions.GetAsync(q =>
            {
                q.QueryParameters.Date = today;
                q.QueryParameters.ItemId = id;
            }, cancel).OrNoneAsync()
            : Task.FromResult<ActiveOccasionList?>(null);
        var childrenT = kind is DetailKind.Show or DetailKind.Season ? ChildrenAsync(kind, cancel) : Task.FromResult(new List<Item>());
        var filesT = title ? FilesAsync(cancel) : Task.FromResult(new List<MediaFile>());
        await Task.WhenAll(showT, stateT, progressT, favoriteT, creditsT, relatedT, occasionsT, childrenT, filesT);
        var (show, readState, progress, credits, related, children) = (showT.Result, stateT.Result, progressT.Result, creditsT.Result, relatedT.Result, childrenT.Result);

        // What a show's or season's page says of its episodes and what Play starts.
        EpisodeRow? target = null;
        WatchState? nextState = null;
        IReadOnlyDictionary<Guid, Mark> marks = new Dictionary<Guid, Mark>();
        Item? next = null;
        if (kind == DetailKind.Show)
        {
            next = await ShowTargetAsync(progress, children, cancel);
        }
        else if (kind == DetailKind.Season)
        {
            marks = await reader.ReadAsync(children, cancel);
            next = SeasonTarget(children, marks);
        }
        if (next?.Id is { } nextId)
        {
            nextState = await api.Profiles[profile].WatchState[nextId].GetAsync(cancellationToken: cancel).OrNoneAsync();
            target = Row(next, nextState is null ? Mark.None : Mark.Of(nextState, next), nextState);
        }

        var occasions = await OccasionShelvesAsync(occasionsT.Result, cancel);
        var seasonMarks = progress?.SeasonProgress?.Where(p => p.SeasonId is not null).ToDictionary(p => p.SeasonId!.Value) ?? [];

        // Everything is read: show it in one go.
        item = read;
        state = readState;
        files = filesT.Result;
        (targetItem, targetState) = (next, nextState);
        loaded = true;
        Kind = kind;
        OnPropertyChanged(nameof(PreviousLabel));
        OnPropertyChanged(nameof(NextLabel));
        Heading(read, kind, show, progress, children);
        Overview = read.Metadata?.Overview;
        Poster = read.PosterUrl;
        Backdrop = read.BackdropUrl ?? show?.BackdropUrl;
        IsUnavailable = read.Unavailable == true;
        IsFavorite = await favoriteT is not null;
        WatchStep = kind switch
        {
            DetailKind.Show => progress?.WatchStep ?? WatchSteps.Unwatched,
            DetailKind.Season => seasonMarks.GetValueOrDefault(id)?.WatchStep ?? WatchSteps.Watched,
            _ => readState is null ? WatchSteps.Unwatched : Mark.Of(readState, read).Step,
        };
        ForSetting = read.Audience;
        ForName = read.ShownAudience is { } shown ? ForChoices.FirstOrDefault(c => c.Audience == shown)?.Name : null;
        OnPropertyChanged(nameof(CanGoToShow));
        OnPropertyChanged(nameof(CanGoToSeason));
        OnPropertyChanged(nameof(CanSetFor));

        seasonIds = kind == DetailKind.Show ? children.Where(c => c.Id is not null).Select(c => c.Id!.Value).ToList() : [];
        episodeItems = kind == DetailKind.Season ? children : [];
        Seasons.Patch(kind == DetailKind.Show
            ? children.Select(s => Cards.Item(s, seasonMarks.GetValueOrDefault(s.Id ?? Guid.Empty)?.WatchStep ?? WatchSteps.Watched,
                subtitle: Titles.SeasonLine(s, seasonMarks.GetValueOrDefault(s.Id ?? Guid.Empty)?.Episodes ?? 0, read.Metadata?.RuntimeMinutes))).OfType<Card>().ToList()
            : [], c => c.Key);
        Episodes.Patch(kind == DetailKind.Season
            ? children.Select(e => Row(e, marks.GetValueOrDefault(e.Id!.Value) ?? Mark.None, null)).ToList()
            : [], r => r.Id);
        NextUp = target;

        var editions = (read.Editions ?? []).Where(e => e.Id is not null)
            .Select(e => new EditionChoice(e.Id!.Value, string.IsNullOrWhiteSpace(e.Name) ? "Standard" : e.Name!, EditionLine(e))).ToList();
        Editions.Patch(editions, e => e.Id);
        OnPropertyChanged(nameof(HasEditions));
        var saved = readState?.PositionMs is > 0 ? editions.FirstOrDefault(e => e.Id == readState.EditionId) : null;
        defaultEdition = read.Editions?.FirstOrDefault(e => e.IsDefault == true)?.Id;
        var fallback = defaultEdition is { } d ? editions.FirstOrDefault(e => e.Id == d) : null;
        SelectedEdition = saved ?? editions.FirstOrDefault(e => e.Id == SelectedEdition?.Id) ?? fallback ?? editions.FirstOrDefault();

        Cast.Patch((credits?.Cast ?? []).Select(c => Cards.Person(c.PersonId, c.Name, c.HeadshotUrl, c.Character)).OfType<Card>().DistinctBy(c => c.Key).ToList(), c => c.Key);
        Crew.Patch(MergeCrew(credits?.Crew ?? []), c => c.Key);
        RelatedShelves.Patch((related?.Collections ?? []).Where(r => r.Collection?.Id is not null)
            .Select(r => new HomeShelf(r.Collection!.Id!.ToString()!, r.Collection.Name ?? "",
                (r.Items ?? []).Where(i => i.Id != id).Select(i => Cards.Item(i)).OfType<Card>().ToList(),
                new CollectionRoute(r.Collection.Id!.Value), $"See all {r.Collection.Name}")).Where(s => s.Cards.Count > 0).ToList(), s => s.Key);
        OccasionShelves.Patch(occasions, s => s.Key);
        Previous = Neighbor(related?.Previous);
        Next = Neighbor(related?.Next);

        watching = [id];
        foreach (var child in children) if (child.Id is { } c) watching.Add(c);
        if (target?.Id is { } t) watching.Add(t);
        if (showId is { } s) watching.Add(s);
        ShowAudio();
        Refresh();
    }

    /// <summary>The item's files, for Audio; none when they can't be read, which turns off only the pick.</summary>
    private async Task<List<MediaFile>> FilesAsync(CancellationToken cancel)
    {
        try
        {
            return (await signedIn.Api.MediaFiles.GetAsync(q => q.QueryParameters.ItemId = id, cancel))?.Items ?? [];
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>Audio's tracks from the file of the chosen edition, keeping a pick that file holds.</summary>
    private void ShowAudio()
    {
        var copy = item?.Editions?.FirstOrDefault(e => e.Id == SelectedEdition?.Id)?.Copies?.FirstOrDefault()?.MediaFileId;
        var file = files.FirstOrDefault(f => f.Id is not null && f.Id == copy) ?? files.FirstOrDefault();
        var audio = (file?.Tracks ?? []).Where(t => t.Kind == TrackKind.Audio && t.Id is not null).OrderBy(t => t.StreamIndex ?? 0).ToList();
        List<AudioChoice> choices = audio.Count > 1 ? [.. audio.Select(t => new AudioChoice(t.Id!.Value, MediaText.TrackLabel(t)))] : [];
        if (choices.All(c => c.Id != audioPick)) audioPick = null;
        var shown = audioPick ?? MediaText.DefaultAudio(audio)?.Id;
        showingAudio = true;
        AudioTracks.Patch(choices, c => c.Id);
        SelectedAudio = choices.FirstOrDefault(c => c.Id == shown);
        showingAudio = false;
        OnPropertyChanged(nameof(HasAudioChoices));
    }

    private Card? Neighbor(Item? neighbor) =>
        neighbor is null ? null
        : neighbor.Kind == ItemKind.Episode
            ? Cards.Item(neighbor, subtitle: Words.Join(Titles.EpisodeCode(neighbor), Titles.EpisodeTitle(neighbor)))
            : Cards.Item(neighbor);

    private void Heading(Item read, DetailKind kind, Item? show, ShowProgress? progress, List<Item> children)
    {
        var genres = Words.List((read.Genres ?? []).Select(g => g.Name));
        var rating = Titles.ContentRating(kind is DetailKind.Movie or DetailKind.Show ? read : show);
        switch (kind)
        {
            case DetailKind.Movie:
                Title = Titles.Title(read);
                Eyebrow = null;
                Line = Words.Join(Titles.MovieLine(read), rating, genres);
                break;
            case DetailKind.Show:
                Title = Titles.Title(read);
                Eyebrow = null;
                Line = Words.Join(Titles.ShowLine(read, progress?.Seasons ?? children.Count), rating, genres);
                break;
            case DetailKind.Season:
                Title = Titles.SeasonTitle(read);
                Eyebrow = show is null ? read.ShowTitle : Titles.Title(show);
                Line = Words.Join(Titles.SeasonLine(read, children.Count, show?.Metadata?.RuntimeMinutes, children.FirstOrDefault()), rating);
                break;
            default:
                Title = Titles.EpisodeTitle(read) ?? Titles.EpisodeCode(read);
                Eyebrow = Words.Join(show is null ? read.ShowTitle : Titles.Title(show), Titles.EpisodeCode(read));
                Line = Words.Join(Titles.EpisodeLine(read, true), rating);
                break;
        }
    }

    /// <summary>Play, Start over, Shuffle and Dismiss from the item, its saved place and the chosen edition.</summary>
    private void Refresh()
    {
        if (item is null) return;
        if (Kind is DetailKind.Movie or DetailKind.Episode)
        {
            var inProgress = state?.PositionMs is > 0;
            var mine = inProgress && (state!.EditionId is null || SelectedEdition is null || state.EditionId == SelectedEdition.Id);
            var edition = HasEditions ? SelectedEdition?.Id : null;
            play = new PlayRequest(id) { EditionId = edition, AudioTrackId = audioPick, PositionMs = inProgress && !mine ? 0 : null };
            startOver = mine ? new PlayRequest(id) { EditionId = edition, AudioTrackId = audioPick, PositionMs = 0 } : null;
            PlayLabel = mine ? "Resume" : "Play";
            PlayLine = Words.Join(Kind == DetailKind.Episode ? Titles.EpisodeCode(item) : null, Kind == DetailKind.Episode ? Titles.EpisodeTitle(item) : null,
                mine ? Left(item, state!) : null);
            CanPlay = !IsUnavailable;
            CanStartOver = mine;
            CanDismiss = inProgress;
            CanShuffle = false;
            return;
        }
        var target = NextUp;
        var resumes = target is not null && targetState?.PositionMs is > 0;
        play = target is null ? null : new PlayRequest(target.Id) { EditionId = resumes ? targetState!.EditionId : null };
        startOver = resumes ? new PlayRequest(target!.Id) { PositionMs = 0 } : null;
        PlayLabel = resumes ? "Resume" : "Play";
        PlayLine = target is null ? "" : Words.Join(target.Code, target.Title, resumes && targetItem is not null ? Left(targetItem, targetState!) : null);
        CanPlay = target is not null && !target.Unavailable;
        CanStartOver = resumes;
        CanDismiss = false;
        CanShuffle = Kind == DetailKind.Show ? seasonIds.Count > 0 : episodeItems.Any(e => e.Unavailable != true);
    }

    private static string? Left(Item item, WatchState state) =>
        state.PositionMs is > 0 and var position && (item.Metadata?.RuntimeMinutes is > 0 and var minutes ? minutes * 60_000L : (long?)null) is { } length
            ? TimeText.Left(Math.Max(0, length - position))
            : null;

    private EpisodeRow Row(Item episode, Mark mark, WatchState? saved)
    {
        return new EpisodeRow(
            episode.Id!.Value,
            Titles.EpisodeCode(episode),
            Titles.EpisodeTitle(episode) ?? Titles.EpisodeCode(episode),
            episode.Metadata?.Overview,
            Titles.EpisodeLine(episode, true),
            episode.PosterUrl,
            mark.Step,
            episode.Unavailable == true,
            new ItemRoute(episode.Id!.Value),
            new PlayRequest(episode.Id!.Value) { EditionId = saved?.PositionMs is > 0 ? saved.EditionId : null });
    }

    private static string? EditionLine(Edition edition)
    {
        var best = (edition.Copies ?? []).Where(c => c.Unavailable != true).OrderByDescending(c => c.Height ?? 0).ThenByDescending(c => c.Width ?? 0).FirstOrDefault();
        return Words.Join(
            edition.RuntimeMs is > 0 and var ms ? TimeText.Runtime((int)(ms / 60_000)) : null,
            best is null ? null : best.Quality ?? MediaText.Quality(best.Width, best.Height));
    }

    private static List<Card> MergeCrew(List<Credit> crew) =>
        crew.Where(c => c.PersonId is not null)
            .GroupBy(c => c.PersonId!.Value)
            .Select(g => Cards.Person(g.Key, g.First().Name, g.First().HeadshotUrl, Words.List(g.Select(c => c.Job).Distinct())))
            .OfType<Card>().ToList();

    private async Task<List<Item>> ChildrenAsync(DetailKind kind, CancellationToken cancel) =>
        await Pages.AllAsync<Item>(async offset =>
        {
            var page = await signedIn.Api.Items.GetAsync(q =>
            {
                q.QueryParameters.ParentId = id;
                q.QueryParameters.Kind = kind == DetailKind.Show ? ItemKind.Season : ItemKind.Episode;
                q.QueryParameters.Limit = 200;
                q.QueryParameters.Offset = offset;
            }, cancel);
            return (page?.Items, page?.NextOffset);
        }, cancel);

    private async Task<List<Item>> ShowEpisodesAsync(CancellationToken cancel)
    {
        var all = new List<Item>();
        foreach (var season in seasonIds)
            all.AddRange(await Pages.AllAsync<Item>(async offset =>
            {
                var page = await signedIn.Api.Items.GetAsync(q =>
                {
                    q.QueryParameters.ParentId = season;
                    q.QueryParameters.Kind = ItemKind.Episode;
                    q.QueryParameters.Limit = 200;
                    q.QueryParameters.Offset = offset;
                }, cancel);
                return (page?.Items, page?.NextOffset);
            }, cancel));
        return all;
    }

    /// <summary>A show plays the server's next episode; for a show watched to the end, its first.</summary>
    private async Task<Item?> ShowTargetAsync(ShowProgress? progress, List<Item> seasons, CancellationToken cancel)
    {
        var api = signedIn.Api;
        if (progress?.NextEpisodeId is { } next) return await api.Items[next].GetAsync(cancellationToken: cancel).OrNoneAsync();
        var first = (progress?.SeasonProgress?.FirstOrDefault()?.SeasonId) ?? seasons.FirstOrDefault()?.Id;
        if (first is not { } season) return null;
        return (await api.Items.GetAsync(q =>
        {
            q.QueryParameters.ParentId = season;
            q.QueryParameters.Kind = ItemKind.Episode;
            q.QueryParameters.Limit = 1;
        }, cancel))?.Items?.FirstOrDefault();
    }

    /// <summary>
    /// The episode in progress (the latest played of several), else the one after the latest played that
    /// is watched, else the first unwatched, else the first; an episode without a file only when none has.
    /// </summary>
    private static Item? SeasonTarget(List<Item> episodes, IReadOnlyDictionary<Guid, Mark> marks)
    {
        var playable = episodes.Where(e => e.Unavailable != true).ToList();
        var pool = playable.Count > 0 ? playable : episodes;
        Mark Of(Item e) => marks.GetValueOrDefault(e.Id!.Value) ?? Mark.None;
        var progress = pool.Where(e => WatchSteps.IsPartial(Of(e).Step)).OrderByDescending(e => Of(e).LastPlayed).FirstOrDefault();
        if (progress is not null) return progress;
        var last = pool.Where(e => WatchSteps.IsWatched(Of(e).Step) && Of(e).LastPlayed is not null).OrderByDescending(e => Of(e).LastPlayed).FirstOrDefault();
        if (last is not null && pool.IndexOf(last) + 1 < pool.Count) return pool[pool.IndexOf(last) + 1];
        return pool.FirstOrDefault(e => !WatchSteps.IsWatched(Of(e).Step)) ?? pool.FirstOrDefault();
    }

    private async Task<List<HomeShelf>> OccasionShelvesAsync(ActiveOccasionList? active, CancellationToken cancel)
    {
        var shelves = new List<HomeShelf>();
        foreach (var occasion in (active?.Items ?? []).Where(o => o.Id is not null))
        {
            var page = await signedIn.Api.Items.GetAsync(q =>
            {
                q.QueryParameters.OccasionId = occasion.Id;
                q.QueryParameters.Sort = ItemSort.Daily;
                q.QueryParameters.Limit = 20;
            }, cancel);
            var items = (page?.Items ?? []).Where(i => i.Id is not null && i.Id != id).ToList();
            var marks = await reader.ReadAsync(items, cancel);
            var cards = items.Select(i => Cards.Item(i, marks)).OfType<Card>().ToList();
            if (cards.Count > 0)
                shelves.Add(new HomeShelf(occasion.Id!.ToString()!, string.IsNullOrWhiteSpace(occasion.Headline) ? occasion.Name ?? "" : occasion.Headline!,
                    cards, new OccasionRoute(occasion.Id!.Value), $"See all {occasion.Name}"));
        }
        return shelves;
    }
}

internal static class Shuffling
{
    /// <summary>A uniformly random order of ids (Fisher-Yates).</summary>
    public static List<Guid> Order(List<Guid> ids, Random random)
    {
        var order = ids.ToList();
        for (var i = order.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        return order;
    }
}
