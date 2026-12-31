using Microsoft.Kiota.Abstractions;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Browse;

/// <summary>Makes the tile of each thing a browsing screen lists; null for one the server sent without what the tile needs.</summary>
public static class Cards
{
    /// <summary>
    /// A movie, show, season or episode. A show's subline counts its seasons (from <paramref name="seasons"/>);
    /// an episode's names its show, or with <paramref name="inContext"/> its air date.
    /// </summary>
    public static Card? Item(Item item, int watchStep = WatchSteps.Unwatched, int seasons = 0, bool inContext = false, string? subtitle = null)
    {
        if (item.Id is not { } id || item.Kind is not { } kind) return null;
        var episode = kind == ItemKind.Episode;
        return new Card(
            id.ToString(),
            kind == ItemKind.Season ? Titles.SeasonTitle(item) : Titles.Title(item),
            subtitle ?? kind switch
            {
                ItemKind.Movie => Titles.MovieLine(item),
                ItemKind.Show => Titles.ShowLine(item, seasons),
                ItemKind.Season => Titles.SeasonLine(item, 0),
                _ => Titles.EpisodeLine(item, inContext),
            },
            Wide(item, kind),
            episode ? CardShape.Landscape : CardShape.Poster,
            watchStep,
            new ItemRoute(id));
    }

    internal static Card? Item(Item item, IReadOnlyDictionary<Guid, Mark> marks, bool inContext = false)
    {
        if (item.Id is not { } id) return null;
        var mark = marks.GetValueOrDefault(id);
        return Item(item, mark?.Step ?? WatchSteps.Unwatched, mark?.Seasons ?? 0, inContext);
    }

    /// <summary>A landscape tile of a movie or show (a backdrop), for the rows of Home that draw wide tiles.</summary>
    internal static Card? WideItem(Item item, int watchStep, string? subtitle = null) =>
        Item(item, watchStep, subtitle: subtitle) is { } card ? card with { Shape = CardShape.Landscape, Artwork = Wide(item, item.Kind!.Value, true) } : null;

    private static string? Wide(Item item, ItemKind kind, bool wide = false) =>
        wide && kind != ItemKind.Episode ? item.BackdropUrl ?? item.PosterUrl : item.PosterUrl;

    /// <summary>A movie collection; "3 movies", its step as the server counts it.</summary>
    public static Card? Collection(Collection collection) =>
        collection.Id is { } id
            ? new Card(id.ToString(), collection.Name ?? "", Words.Count(collection.MovieCount ?? 0, "movie"), collection.PosterUrl, CardShape.Poster,
                collection.WatchStep ?? WatchSteps.Unwatched, new CollectionRoute(id))
            : null;

    /// <summary>A person as a circle; <paramref name="detail"/> is the character or the jobs.</summary>
    public static Card? Person(Guid? id, string? name, string? headshot, string? detail = null) =>
        id is { } personId
            ? new Card(personId.ToString(), name ?? "", detail, headshot, CardShape.Circle, WatchSteps.Watched, new PersonRoute(personId))
            : null;

    /// <summary>A video. Choosing it plays it, as there is no screen of its own here.</summary>
    public static Card? Video(YouTubeVideo video, DateOnly today, string? subtitle = null) =>
        video.Id is { } id
            ? new Card(id.ToString(), video.Title ?? "", subtitle ?? Titles.VideoLine(video, false, today), video.PosterUrl, CardShape.Landscape,
                video.WatchStep ?? WatchSteps.Title(video.Watched == true, video.PositionMs ?? 0, video.DurationMs),
                new PlayerRoute(new PlayRequest(id)))
            : null;

    /// <summary>A station on air, as Home's On now draws it: "Movies: Marvel", and what is on.</summary>
    public static Card? Station(Station station) =>
        station.Id is { } id
            ? new Card(id.ToString(), StationName(station), OnNow(station.OnAir), station.ImageUrl,
                station.Kind == PlaylistKind.Music ? CardShape.Square : CardShape.Landscape, WatchSteps.Watched, new StationPlayerRoute(id))
            : null;

    private static string StationName(Station station) => station.Kind switch
    {
        PlaylistKind.Movies => $"Movies: {station.Name}",
        PlaylistKind.Tv => $"TV: {station.Name}",
        PlaylistKind.Music => $"Music: {station.Name}",
        PlaylistKind.Youtube => $"YouTube: {station.Name}",
        _ => station.Name ?? "",
    };

    private static string? OnNow(StationOnAir? onAir) => onAir?.Now is { } now && ProgramTitle(now) is { Length: > 0 } title ? $"On now: {title}" : null;

    /// <summary>A movie by its title, an episode by its show and code, a song by its artist.</summary>
    internal static string ProgramTitle(StationProgram program)
    {
        if (program.Song is { } song) return $"{song.Title} · {song.ArtistName}";
        if (program.Item is not { } item) return "";
        return program.Show is { } show ? $"{Titles.Title(show)} · {Titles.EpisodeCode(item)}" : Titles.Title(item);
    }
}
