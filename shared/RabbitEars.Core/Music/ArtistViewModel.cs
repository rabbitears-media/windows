using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Music;

/// <summary>An artist: Play and Shuffle, the five Popular songs, and the albums newest first.</summary>
public sealed partial class ArtistViewModel : ScreenViewModel
{
    private const int PopularCount = 5;

    private readonly SignedIn signedIn;
    private readonly MusicPlayer player;
    private readonly Guid id;
    private List<MusicSong> popular = [];
    private Guid? libraryId;

    public ArtistViewModel(SignedIn signedIn, ArtistRoute route, MusicPlayer player)
    {
        this.signedIn = signedIn;
        this.player = player;
        id = route.ArtistId;
        Adds = AddTarget.ByRoute(route)!;
        FollowLive(signedIn.Live, EventKind.Library, e => e.LibraryId is null || e.LibraryId == libraryId);
        Follow(player.OnSongChanged(() => MusicCards.MarkPlaying(Popular, player.PlayingSongId)));
    }

    /// <summary>What Add to playlist and Add to station add: the artist.</summary>
    public AddTarget Adds { get; }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    /// <summary>"12 albums · 140 songs · Rock".</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = "";

    [ObservableProperty]
    public partial string? Overview { get; private set; }

    [ObservableProperty]
    public partial string? Artwork { get; private set; }

    /// <summary>The songs most played across the server's profiles, numbered by rank.</summary>
    public ObservableCollection<SongRow> Popular { get; } = [];

    /// <summary>The artist's albums, newest first, each captioned by its year.</summary>
    public ObservableCollection<Card> Albums { get; } = [];

    /// <summary>Every song of the artist, album by album, oldest album first.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PlayAsync() => PlayAllAsync(shuffled: false);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ShuffleAsync() => PlayAllAsync(shuffled: true);

    /// <summary>Plays Popular from the row.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PlaySongAsync(SongRow row) =>
        player.PlayAsync(popular, Math.Max(0, popular.FindIndex(s => s.Id == row.Id)), Name);

    [RelayCommand]
    private void Open(Card card) => signedIn.Navigator.Go(card.Route);

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var api = signedIn.Api.Music;
        var artist = api.Artists[id].GetAsync(cancellationToken: cancel);
        var albums = Pages.AllAsync(async offset =>
        {
            var page = await api.Albums.GetAsync(q =>
            {
                (q.QueryParameters.ArtistId, q.QueryParameters.Sort) = (id, MusicAlbumSort.Year);
                (q.QueryParameters.Limit, q.QueryParameters.Offset) = (MusicViewModel.PageSize, offset);
            }, cancel);
            return (page?.Items, page?.NextOffset);
        });
        var top = api.Songs.GetAsync(q =>
        {
            (q.QueryParameters.ArtistId, q.QueryParameters.Sort, q.QueryParameters.Limit) = (id, MusicSongSort.Popular, PopularCount);
        }, cancel);
        await Task.WhenAll(artist, albums, top);
        var shown = await artist ?? throw new InvalidOperationException("The server sent no artist.");
        libraryId = shown.LibraryId;
        Name = shown.Name ?? "";
        Line = Words.Join(Words.Count(shown.AlbumCount ?? 0, "album"), Words.Count(shown.SongCount ?? 0, "song"), shown.Genres?.FirstOrDefault()?.Name);
        Overview = shown.Overview;
        Artwork = shown.PosterUrl;
        popular = (await top)?.Items ?? [];
        var playing = player.PlayingSongId;
        Popular.Patch(popular.Select((s, i) => MusicCards.Song(s, MusicCards.Number(i + 1), null, playing)).ToList(), r => r.Key);
        Albums.Patch((await albums).Select(a => MusicCards.Album(a, a.Year?.ToString(CultureInfo.InvariantCulture))).ToList(), c => c.Key);
    }

    private async Task PlayAllAsync(bool shuffled)
    {
        List<MusicSong> songs;
        try
        {
            songs = await Pages.AllAsync(async offset =>
            {
                var page = await signedIn.Api.Music.Songs.GetAsync(q =>
                {
                    (q.QueryParameters.ArtistId, q.QueryParameters.Sort) = (id, MusicSongSort.Released);
                    (q.QueryParameters.Limit, q.QueryParameters.Offset) = (MusicViewModel.PageSize, offset);
                });
                return (page?.Items, page?.NextOffset);
            });
        }
        catch (Exception e)
        {
            player.Tell(Describe(e));
            return;
        }
        if (songs.Count > 0) await player.PlayAsync(songs, 0, Name, shuffled: shuffled);
    }
}
