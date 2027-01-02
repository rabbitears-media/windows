using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Format;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using RabbitEars.Core.YouTube;

namespace RabbitEars.Core;

/// <summary>
/// The menu of one tile, row or page, read from the replica as it stands: its <see cref="Sections"/>
/// and what each row does. Add to playlist and Add to station open the app's dialogs with
/// <see cref="Adds"/>; Watch Together is the page's, Download the downloading app's; this runs every
/// other row, its writes queued. A row it cannot run, as Go to show of an episode without one, is
/// left out. Stations, people and kinds this build does not know have no menu.
/// </summary>
public sealed class ItemMenu
{
    private readonly SignedIn signedIn;
    private readonly Facts facts;
    private readonly Func<Task>? play;
    private readonly HomeViewModel? home;

    private ItemMenu(SignedIn signedIn, Facts facts, Func<Task>? play, IReadOnlyList<IReadOnlyList<MenuEntry>> sections, HomeViewModel? home)
    {
        (this.signedIn, this.facts, this.play, this.home) = (signedIn, facts, play, home);
        Sections = [.. sections.Select(s => (IReadOnlyList<MenuEntry>)[.. s.Where(Runs)]).Where(s => s.Count > 0)];
    }

    public IReadOnlyList<IReadOnlyList<MenuEntry>> Sections { get; }

    public MenuSubject Subject => facts.Subject;

    /// <summary>What Add to playlist and Add to station add.</summary>
    public AddTarget Adds => facts.Subject switch
    {
        MenuSubject.Movie => new(PlaylistKind.Movies, facts.Id),
        MenuSubject.Collection => new(PlaylistKind.Movies, CollectionId: facts.Id),
        MenuSubject.Show or MenuSubject.Season or MenuSubject.Episode => new(PlaylistKind.Tv, facts.Id),
        MenuSubject.Video or MenuSubject.Channel => new(PlaylistKind.Youtube, facts.Id),
        _ => new(PlaylistKind.Music, facts.Id),
    };

    /// <summary>
    /// The menu of <paramref name="row"/>: a <see cref="Card"/>, <see cref="EpisodeRow"/>,
    /// <see cref="SongRow"/>, <see cref="HomeHero"/>, a playlist's <see cref="EntryRow"/> (none for a collection's) or a page's <see cref="Route"/>; null for one
    /// without a menu, or gone from the replica.
    /// </summary>
    /// <param name="screen">The screen the row is on: its Play plays the row where it does (Home's in a playlist or collection, an album's song in its album), and its page's Go to is left out.</param>
    /// <param name="tile">A tile's or row's menu, which leads with Play, Watched and Favorite; a page's More has none of them.</param>
    /// <param name="inProgress">A page's own reading of Start over and Dismiss, as details in the edition chosen there.</param>
    public static async Task<ItemMenu?> ReadAsync(SignedIn signedIn, object? row, ScreenViewModel? screen = null, bool tile = true,
        bool watchTogether = false, bool? inProgress = null)
    {
        if (Of(row, screen) is not { } subject) return null;
        var profile = signedIn.ProfileId;
        var runs = signedIn.Features.Has(ServerFeatures.ShowRuns);
        var facts = await signedIn.Sync.Replica.ReadAsync(db => Read(db, profile, subject.Kind, subject.Id, runs));
        if (facts is null) return null;
        var adult = signedIn.Me.Profiles?.FirstOrDefault(p => p.Id == profile)?.Kind == AccountKind.Adult;
        var downloaded = signedIn.Downloads?.Request(Keep(facts), profile) is not null;
        var sections = MoreMenu.Sections(facts.Subject, adult, inProgress ?? facts.InProgress, facts.Place is not null, signedIn.Downloads is not null, Here(screen),
            facts.Mark, tile ? new MenuTile(facts.Resume, facts.Watched ?? (facts.Step is { } step ? WatchSteps.IsWatched(step) : null), facts.Favorite, facts.Word) : null,
            watchTogether, downloaded, runs, facts.Run, screen is HomeViewModel shown && shown.Dismisses(row));
        return new ItemMenu(signedIn, facts, PlayHere(signedIn, screen, row) ?? Play(signedIn, facts), sections, screen as HomeViewModel);
    }

    /// <summary>Whether <paramref name="row"/> is of something with a menu, before the replica says whether it still is.</summary>
    public static bool Has(object? row, ScreenViewModel? screen = null) => Of(row, screen) is not null;

    /// <summary>What Download keeps, named and shaped by the replica once planned.</summary>
    public KeepTarget Keeps => Keep(facts);

    /// <summary>Whether a row is off until the server answers: Play and Start over while nothing can play, and Download offline.</summary>
    public bool NeedsServer(MenuEntry entry) => entry.Action switch
    {
        MenuAction.Play or MenuAction.StartOver => !signedIn.Plays(facts.Play?.ItemId ?? facts.Id),
        MenuAction.Download => !entry.On && signedIn.Offline,
        _ => false,
    };

    /// <summary>Runs a row; the notice a person reads when it fails or needs the server, else null.</summary>
    public async Task<string?> RunAsync(MenuEntry entry)
    {
        if (NeedsServer(entry)) return SignedIn.NeedsServer;
        var (queue, profile, id) = (signedIn.Sync.Queue, signedIn.ProfileId, facts.Id);
        try
        {
            await (entry.Action switch
            {
                MenuAction.Play when play is not null => play(),
                MenuAction.MarkWatched => facts.Subject switch
                {
                    MenuSubject.Show or MenuSubject.Season => queue.PutWatchStatesAsync(!entry.On, [id], profile),
                    MenuSubject.Collection => queue.PutWatchStatesAsync(!entry.On, facts.Movies, profile),
                    MenuSubject.Channel => queue.PutChannelWatchStateAsync(!entry.On, id, profile),
                    _ => queue.PutWatchStateAsync(!entry.On, id, profile),
                },
                MenuAction.Favorite => entry.On ? queue.DeleteFavoriteAsync(id, profile) : queue.PutFavoriteAsync(id, profile),
                MenuAction.StartOverProgress => queue.MoveCollectionProgressAsync(profile, id, 0, facts.Movies[0], restart: true),
                MenuAction.SkipToNext => SkipAsync(),
                MenuAction.ClearProgress => queue.ClearCollectionProgressAsync(profile, id),
                MenuAction.DismissRun => facts.Subject == MenuSubject.Collection ? queue.ClearCollectionProgressAsync(profile, id) : queue.DeleteShowRunAsync(profile, facts.Show ?? id),
                MenuAction.StartOver => Go(new PlayerRoute(new PlayRequest(id) { PositionMs = 0 })),
                MenuAction.Dismiss => DismissAsync(),
                MenuAction.GoToShow => Go(new ItemRoute(facts.Show!.Value)),
                MenuAction.GoToSeason => Go(new ItemRoute(facts.Season!.Value)),
                MenuAction.GoToArtist => Go(new ArtistRoute(facts.Artist!.Value)),
                MenuAction.GoToAlbum => Go(new AlbumRoute(facts.Album!.Value)),
                MenuAction.GoToChannel => Go(new ChannelRoute(facts.Channel!.Value)),
                _ => Task.CompletedTask,
            });
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return e is WatchRefusalException ? e.Message : ScreenViewModel.Describe(e);
        }
        return null;
    }

    /// <summary>For: marks the movie or show, a season's or episode's show, or a video's channel; By rating clears a title's mark.</summary>
    public async Task<string?> ChooseAsync(ForChoice choice)
    {
        try
        {
            await signedIn.Sync.Queue.SetAudienceAsync(choice.Audience, facts.Holder!.Value, signedIn.ProfileId);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return ScreenViewModel.Describe(e);
        }
        return null;
    }

    private static KeepTarget Keep(Facts facts) => facts.Subject == MenuSubject.Collection
        ? KeepTarget.Collection(facts.Id, "")
        : new(KeepScope.Item, facts.Id, "", false, facts.Subject is MenuSubject.Song or MenuSubject.Album or MenuSubject.Artist);

    /// <summary>Dismiss: the title's position and runs, and from Home, its tiles.</summary>
    private async Task DismissAsync()
    {
        await signedIn.Sync.Queue.DismissWatchStateAsync(facts.Id, signedIn.ProfileId);
        home?.Hide(facts.Id);
    }

    private Task SkipAsync()
    {
        var (place, index) = (facts.Place!, facts.Place!.Index ?? 0);
        var next = facts.Movies.ElementAtOrDefault(index + 1);
        return signedIn.Sync.Queue.MoveCollectionProgressAsync(signedIn.ProfileId, facts.Id, index, place.ItemId!.Value, skip: true,
            landing: next == Guid.Empty ? null : (index + 1, next));
    }

    private Task Go(Route route)
    {
        signedIn.Navigator.Go(route);
        return Task.CompletedTask;
    }

    private bool Runs(MenuEntry entry) => entry.Action switch
    {
        MenuAction.Play => play is not null,
        MenuAction.GoToShow => facts.Show is not null,
        MenuAction.GoToSeason => facts.Season is not null,
        MenuAction.GoToArtist => facts.Artist is not null,
        MenuAction.GoToAlbum => facts.Album is not null,
        MenuAction.GoToChannel => facts.Channel is not null,
        MenuAction.For => facts.Holder is not null,
        MenuAction.StartOverProgress => facts.Movies.Count > 0,
        _ => true,
    };

    /// <summary>The pages of a screen, whose Go to its rows leave out.</summary>
    internal static MenuGoTo[] Here(ScreenViewModel? screen) => screen switch
    {
        ItemViewModel { Kind: DetailKind.Show } => [MenuGoTo.Show],
        ItemViewModel { Kind: DetailKind.Season } => [MenuGoTo.Season],
        AlbumViewModel => [MenuGoTo.Album],
        ArtistViewModel => [MenuGoTo.Artist],
        ChannelViewModel => [MenuGoTo.Channel],
        _ => [],
    };

    private enum Kind { Title, Collection, Video, Channel, Album, Artist, Song }

    /// <summary>What a row is of: a search's song card is the song, though its route opens its album.</summary>
    private static (Kind Kind, Guid Id)? Of(object? row, ScreenViewModel? screen) => row switch
    {
        Card card when screen?.Plays(card) == true && card.Route is AlbumRoute && Guid.TryParse(card.Key, out var song) => (Kind.Song, song),
        Card card => Of(card.Route, screen),
        HomeHero hero => Of(hero.Details, screen),
        EpisodeRow episode => (Kind.Title, episode.Id),
        SongRow song => (Kind.Song, song.Id),
        EntryRow { Song: { } song } => (Kind.Song, song),
        EntryRow { Video: { } video } => (Kind.Video, video),
        EntryRow { Route: CollectionRoute } => null,
        EntryRow { Route: { } route } => Of(route, screen),
        ItemRoute r => (Kind.Title, r.ItemId),
        CollectionRoute r => (Kind.Collection, r.CollectionId),
        VideoRoute r => (Kind.Video, r.VideoId),
        ChannelRoute r => (Kind.Channel, r.ChannelId),
        AlbumRoute r => (Kind.Album, r.AlbumId),
        ArtistRoute r => (Kind.Artist, r.ArtistId),
        _ => null,
    };

    /// <summary>The screen's own Play of a row it plays in place; null where the row plays as on its own.</summary>
    private static Func<Task>? PlayHere(SignedIn signedIn, ScreenViewModel? screen, object? row) => (screen, row) switch
    {
        (HomeViewModel home, Card card) when home.PlayOf(card) is { } request => () => Played(signedIn, request),
        (_, HomeHero hero) => () => Played(signedIn, hero.Resume),
        ({ } shown, Card card) when shown.Plays(card) => () => PlayChosen(shown, card),
        (_, EpisodeRow episode) => () => Played(signedIn, episode.Play),
        (PlaylistViewModel playlist, EntryRow entry) => () => playlist.PlayEntryCommand.ExecuteAsync(entry),
        (AlbumViewModel album, SongRow song) => () => album.PlaySongCommand.ExecuteAsync(song),
        (ArtistViewModel artist, SongRow song) => () => artist.PlaySongCommand.ExecuteAsync(song),
        (MusicViewModel music, SongRow song) => () => music.PlaySongCommand.ExecuteAsync(song),
        _ => null,
    };

    private static Task PlayChosen(ScreenViewModel shown, Card card)
    {
        shown.PlayChosen(card);
        return Task.CompletedTask;
    }

    /// <summary>Play as the page of the subject plays it; a song plays only where its list does.</summary>
    private static Func<Task>? Play(SignedIn signedIn, Facts facts) => facts switch
    {
        { Play: { } request } => () => Played(signedIn, request),
        { Subject: MenuSubject.Album } => () => PlaySongsAsync(signedIn, new() { AlbumId = facts.Id, Limit = MusicFilter.All }, facts.Source),
        { Subject: MenuSubject.Artist } => () => PlaySongsAsync(signedIn, new() { ArtistId = facts.Id, AlbumsOldestFirst = true, Limit = MusicFilter.All }, facts.Source),
        _ => null,
    };

    private static Task Played(SignedIn signedIn, PlayRequest request)
    {
        signedIn.Navigator.Go(new PlayerRoute(request));
        return Task.CompletedTask;
    }

    private static async Task PlaySongsAsync(SignedIn signedIn, MusicFilter filter, string source)
    {
        var profile = signedIn.ProfileId;
        var songs = await signedIn.Sync.Replica.ReadAsync(db => MusicRows.Songs(db, profile, filter).Rows);
        if (songs.Count > 0) await MusicPlayer.For(signedIn).PlayAsync(songs, 0, source);
    }

    /// <summary>
    /// What the menu reads of its subject. Step is null where there is no watch mark. Play is what a
    /// movie, episode, video or container plays, as its page's Play does; Resume whether that resumes.
    /// Holder is what For marks, Mark its mark.
    /// </summary>
    private sealed record Facts(MenuSubject Subject, Guid Id, bool Favorite)
    {
        public int? Step { get; init; }

        public bool InProgress { get; init; }

        public PlayRequest? Play { get; init; }

        public bool Resume { get; init; }

        /// <summary>A collection's place while it has one that is not finished, with its movies in order.</summary>
        public CollectionProgress? Place { get; init; }

        public List<Guid> Movies { get; init; } = [];

        /// <summary>Where an album's or artist's songs play from, as Now Playing names it.</summary>
        public string Source { get; init; } = "";

        public Guid? Show { get; init; }

        public Guid? Season { get; init; }

        public Guid? Artist { get; init; }

        public Guid? Album { get; init; }

        public Guid? Channel { get; init; }

        public Guid? Holder { get; init; }

        public Audience? Mark { get; init; }

        /// <summary>The mark the menu's toggle reads when it is not the step's: an item with a resume position offers Mark as Watched.</summary>
        public bool? Watched { get; init; }

        /// <summary>What Play says where it starts, continues or restarts a run; null for Play and Resume.</summary>
        public string? Word { get; init; }

        /// <summary>A show's or season's run is active.</summary>
        public bool Run { get; init; }
    }

    private static Facts? Read(SqliteConnection db, Guid profile, Kind kind, Guid id, bool runs)
    {
        var favorite = CatalogRows.IsFavorite(db, profile, id);
        WatchState? StateOf(Guid? item) => item is { } i ? ReplicaRows.WatchStates(db, profile, [i]).FirstOrDefault() : null;
        Audience? MarkOf(Guid? item) => item is { } i ? ReplicaRows.Known<Audience>(db.Text("SELECT audience FROM item WHERE id = ?1", i)) : null;
        switch (kind)
        {
            case Kind.Title:
                return CatalogRows.Item(db, profile, id) is { } item ? Title(db, profile, item, favorite, StateOf, MarkOf, runs) : null;
            case Kind.Collection:
                if (CatalogRows.Collections(db, profile, id).SingleOrDefault() is not { } collection) return null;
                var movies = CatalogRows.CollectionMovies(db, profile, id).Select(m => m.Id!.Value).ToList();
                var place = CatalogRows.CollectionPlace(db, profile, id, movies);
                var current = place is { Status: ContainerProgressStatus.Resuming or ContainerProgressStatus.Next, ItemId: { } at } ? at : (Guid?)null;
                var resumes = place?.Status == ContainerProgressStatus.Resuming;
                var held = runs ? ReplicaRows.WatchStates(db, profile, movies).Where(w => w.Watched == true).Select(w => w.ItemId).ToHashSet() : [];
                var first = runs && held.Count > 0 && held.Count < movies.Count ? movies.FirstOrDefault(m => !held.Contains(m)) : movies.FirstOrDefault();
                var target = current ?? (first == Guid.Empty ? (Guid?)null : first);
                return new(MenuSubject.Collection, id, favorite)
                {
                    Word = runs ? RunWords.Of(current is not null, movies.Count, held.Count) : null,
                    Step = collection.WatchStep ?? WatchSteps.Unwatched,
                    Place = current is null ? null : place,
                    Movies = movies,
                    Resume = resumes,
                    Play = target is { } t ? new PlayRequest(t) { CollectionId = id, EditionId = resumes ? StateOf(t)?.EditionId : null } : null,
                };
            case Kind.Video:
                if (YouTubeRows.Videos(db, profile, new() { Id = id, Open = true }).Rows.FirstOrDefault() is not { } video) return null;
                return new(MenuSubject.Video, id, favorite)
                {
                    Step = YouTubeCards.Step(video),
                    InProgress = video.PositionMs > 0,
                    Resume = video.PositionMs > 0,
                    Play = new PlayRequest(id),
                    Channel = video.ChannelId,
                    Holder = video.ChannelId,
                    Mark = MarkOf(video.ChannelId),
                };
            case Kind.Channel:
                if (YouTubeRows.Channels(db, profile, id: id).FirstOrDefault() is not { } channel) return null;
                var next = YouTubeRows.Play(db, profile, id);
                return new(MenuSubject.Channel, id, favorite)
                {
                    Step = YouTubeCards.Step(channel),
                    Resume = StateOf(next)?.PositionMs > 0,
                    Play = next is { } v ? new PlayRequest(v) : null,
                    Holder = id,
                    Mark = channel.Audience,
                };
            case Kind.Album:
                return MusicRows.Albums(db, profile, new() { Id = id }).Rows.FirstOrDefault() is { } album
                    ? new(MenuSubject.Album, id, favorite) { Artist = album.ArtistId, Source = album.Title ?? "" }
                    : null;
            case Kind.Artist:
                return MusicRows.Artists(db, profile, new() { Id = id }).Rows.FirstOrDefault() is { } artist
                    ? new(MenuSubject.Artist, id, favorite) { Source = artist.Name ?? "" }
                    : null;
            default:
                return MusicRows.Songs(db, profile, new() { Id = id }).Rows.FirstOrDefault() is { } song
                    ? new(MenuSubject.Song, id, favorite) { Artist = song.ArtistId, Album = song.AlbumId }
                    : null;
        }
    }

    /// <summary>A movie, show, season or episode, its Play and watching as its details read them; null for another kind.</summary>
    private static Facts? Title(SqliteConnection db, Guid profile, Item item, bool favorite, Func<Guid?, WatchState?> stateOf, Func<Guid?, Audience?> markOf, bool runs)
    {
        var id = item.Id!.Value;
        switch (item.Kind)
        {
            case ItemKind.Movie or ItemKind.Episode:
                var state = stateOf(id);
                var episode = item.Kind == ItemKind.Episode;
                return new(episode ? MenuSubject.Episode : MenuSubject.Movie, id, favorite)
                {
                    Step = state is null ? WatchSteps.Unwatched : Mark.Of(state, item).Step,
                    Watched = state?.PositionMs > 0 ? false : null,
                    InProgress = state?.PositionMs > 0,
                    Resume = state?.PositionMs > 0,
                    Play = item.Unavailable == true ? null : new PlayRequest(id),
                    Show = episode ? item.ShowId : null,
                    Season = episode ? item.ParentId : null,
                    Holder = episode ? item.ShowId : id,
                    Mark = episode ? markOf(item.ShowId) : item.Audience,
                };
            case ItemKind.Show:
                var progress = CatalogRows.ShowProgress(db, profile, [id], runs).FirstOrDefault();
#pragma warning disable CS0618
                var next = (runs ? progress?.PlayButton?.EpisodeId : progress?.NextEpisodeId) is { } n ? ReplicaRows.ItemsByIds(db, profile, [n]).FirstOrDefault() : null;
#pragma warning restore CS0618
                return Container(MenuSubject.Show, item, favorite, progress?.WatchStep ?? WatchSteps.Unwatched, next, stateOf, runs ? id : null, progress?.PlayButton) with
                {
                    Holder = id,
                    Mark = item.Audience,
                };
            case ItemKind.Season:
                var episodes = CatalogRows.Children(db, profile, id);
                var marks = ReplicaMarks.Read(db, profile, [item, .. episodes]);
                var pressed = runs && item.ShowId is { } showId
                    ? CatalogRows.ShowProgress(db, profile, [showId], runs: true).FirstOrDefault()?.SeasonProgress?.FirstOrDefault(p => p.SeasonId == id)?.PlayButton : null;
                var target = runs ? episodes.FirstOrDefault(e => e.Id == pressed?.EpisodeId) : ItemViewModel.SeasonTarget(episodes, marks);
                return Container(MenuSubject.Season, item, favorite, marks.GetValueOrDefault(id)?.Step ?? WatchSteps.Watched,
                    target, stateOf, runs ? item.ShowId : null, pressed) with
                {
                    Show = item.ShowId,
                    Holder = item.ShowId,
                    Mark = markOf(item.ShowId),
                };
            default:
                return null;
        }
    }

    /// <summary>A show or season, whose Play plays the episode its details pick, resumed in its edition.</summary>
    private static Facts Container(MenuSubject subject, Item item, bool favorite, int step, Item? target, Func<Guid?, WatchState?> stateOf, Guid? show, PlayButton? button)
    {
        var state = stateOf(target?.Id);
        var resumes = state?.PositionMs > 0;
        return new(subject, item.Id!.Value, favorite)
        {
            Step = step,
            Resume = resumes,
            Play = target is { Id: { } t, Unavailable: not true } ? new PlayRequest(t) { EditionId = resumes ? state!.EditionId : null, ShowId = show } : null,
            Word = show is not null && button is not null ? RunWords.Of(button.State) : null,
            Run = show is not null && button?.State == PlayButtonState.Active_run,
        };
    }
}
