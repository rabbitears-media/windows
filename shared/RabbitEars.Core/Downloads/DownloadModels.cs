using System.Text.Json.Serialization;
using RabbitEars.Api.Models;

namespace RabbitEars.Core.Downloads;

public enum KeepScope { Item, Collection, Playlist }

/// <summary>
/// What a Download entry asks for. A movie, episode, song or video stands for itself; anything else
/// is standing, covering what it holds as that changes. Identity is the scope and id alone.
/// </summary>
public sealed record KeepTarget(KeepScope Scope, Guid Id, string Name, bool Standing, bool Music = false, Guid? EditionId = null)
{
    public bool Equals(KeepTarget? other) => other is not null && Scope == other.Scope && Id == other.Id;

    public override int GetHashCode() => HashCode.Combine(Scope, Id);

    /// <summary>A movie or episode, at the edition asked for; a show or season stands.</summary>
    public static KeepTarget Title(Guid id, ItemKind? kind, string name, Guid? edition = null)
    {
        var single = kind is ItemKind.Movie or ItemKind.Episode;
        return new(KeepScope.Item, id, name, !single, EditionId: single ? edition : null);
    }

    public static KeepTarget Song(Guid id, string name) => new(KeepScope.Item, id, name, false, true);

    public static KeepTarget Album(Guid id, string name) => new(KeepScope.Item, id, name, true, true);

    public static KeepTarget Artist(Guid id, string name) => new(KeepScope.Item, id, name, true, true);

    public static KeepTarget Video(Guid id, string name) => new(KeepScope.Item, id, name, false);

    public static KeepTarget Channel(Guid id, string name) => new(KeepScope.Item, id, name, true);

    public static KeepTarget Collection(Guid id, string name) => new(KeepScope.Collection, id, name, true);

    public static KeepTarget Playlist(Guid id, string name, bool music) => new(KeepScope.Playlist, id, name, true, music);

    /// <summary>What a tile, row or page adds, as a download; its name and whether it stands are the replica's once planned.</summary>
    public static KeepTarget? Of(AddTarget? add) => add switch
    {
        { CollectionId: { } id } => Collection(id, ""),
        { PlaylistId: { } id } => Playlist(id, "", add.Kind == PlaylistKind.Music),
        { ItemId: { } id } => new(KeepScope.Item, id, "", false, add.Kind == PlaylistKind.Music, add.EditionId),
        _ => null,
    };
}

public enum TitleState { Pending, WaitingForSpace, Preparing, Downloading, OnDevice, Failed }

/// <summary>A text subtitle kept beside a stored title, as WebVTT.</summary>
public sealed record StoredSubtitle(Guid TrackId, string? Language, string? Title, bool Forced, string File);

/// <summary>A download the server made for this device: what fetches its file and what releases it.</summary>
public sealed record DownloadClaim(Guid Id, Guid ProfileId, string Container)
{
    /// <summary>Held by the server until the file is ready, then served.</summary>
    [JsonIgnore]
    public string File => $"/api/v2/downloads/{Id}/file?wait=1";
}

/// <summary>One title's single stored copy on this device, whichever requests and profiles cover it.</summary>
public sealed record StoredTitle
{
    public required Guid ItemId { get; init; }

    public required DownloadTitle_kind Kind { get; init; }

    public required Guid LibraryId { get; init; }

    public Guid? EditionId { get; init; }

    /// <summary>The server's file this copy is of, once fetched.</summary>
    public Guid? MediaFileId { get; init; }

    public required DownloadQuality Quality { get; init; }

    public long SizeBytes { get; init; }

    public long? RuntimeMs { get; init; }

    public TitleState State { get; init; }

    /// <summary>Why it failed, as the Downloads list says.</summary>
    public string? Reason { get; init; }

    /// <summary>The file's name in the media folder, once fetched.</summary>
    public string? File { get; init; }

    public IReadOnlyList<StoredSubtitle> Subtitles { get; init; } = [];

    /// <summary>The server's claim on the file, kept until released so no pass, retry or relaunch claims twice.</summary>
    public DownloadClaim? Claim { get; init; }

    /// <summary>The validator of the part fetched so far, which a resumed transfer sends as If-Range.</summary>
    public string? ETag { get; init; }

    /// <summary>What holds it in the replica: season and show, album and artists, or channel.</summary>
    public IReadOnlyList<Guid> Above { get; init; } = [];

    /// <summary>The artwork addresses of it and what holds it, kept for offline in the art folder.</summary>
    public IReadOnlyList<string> Art { get; init; } = [];

    /// <summary>The server's 409: it will never let this device keep the title, so only Try Again asks again.</summary>
    [JsonIgnore]
    public bool Unkeepable => State == TitleState.Failed && Reason == DownloadStore.Unkeepable;

    /// <summary>Counted as used: on the device or on its way.</summary>
    [JsonIgnore]
    public bool HoldsSpace => State is TitleState.Preparing or TitleState.Downloading or TitleState.OnDevice;
}

/// <summary>One profile's standing or single request, with what it covers now in play order.</summary>
public sealed record DownloadRequest(Guid ProfileId, KeepTarget Target, DownloadQuality Quality, IReadOnlyList<Guid> Titles, DateTimeOffset CreatedAt)
{
    /// <summary>The artwork addresses a collection or playlist asked for shows with, kept for offline in the art folder.</summary>
    public IReadOnlyList<string> Art { get; init; } = [];
}

/// <summary>A profile's Downloads preferences on this device.</summary>
public sealed record DownloadSettings
{
    public bool PreferLocal { get; init; } = true;

    /// <summary>By library: the quality its titles download at; absent is the kind's default.</summary>
    public IReadOnlyDictionary<Guid, DownloadQuality> Qualities { get; init; } = new Dictionary<Guid, DownloadQuality>();

    /// <summary>By library: whether a watched title stays; absent is <see cref="KeepsWatched"/>.</summary>
    public IReadOnlyDictionary<Guid, bool> Keep { get; init; } = new Dictionary<Guid, bool>();

    public bool KeepsWatched { get; init; } = true;

    /// <summary>Off after Don't ask again on a big request.</summary>
    public bool ConfirmBig { get; init; } = true;

    /// <summary>Music always keeps what was heard.</summary>
    public bool Keeps(Guid library, LibraryKind kind) => kind == LibraryKind.Music || Keep.GetValueOrDefault(library, KeepsWatched);

    /// <summary>Movies 1080p, music AAC 256, and TV and YouTube 720p, unless set.</summary>
    public DownloadQuality Quality(Guid library, LibraryKind kind) =>
        Qualities.TryGetValue(library, out var set) ? set : kind switch
        {
            LibraryKind.Movies => DownloadQuality.OneZeroEightZerop,
            LibraryKind.Music => DownloadQuality.Aac256,
            _ => DownloadQuality.SevenTwoZerop,
        };

    public static LibraryKind LibraryOf(DownloadTitle_kind kind) => kind switch
    {
        DownloadTitle_kind.Movie => LibraryKind.Movies,
        DownloadTitle_kind.Episode => LibraryKind.Tv,
        DownloadTitle_kind.Song => LibraryKind.Music,
        _ => LibraryKind.Youtube,
    };
}

/// <summary>What a request would keep, for "This is a lot" before it is kept.</summary>
public sealed record DownloadPlan(Guid ProfileId, KeepTarget Target, DownloadQuality Quality, IReadOnlyList<DownloadTitle> Titles)
{
    public int Count => Titles.Count;

    public long SizeBytes => Titles.Sum(t => t.SizeBytes ?? 0);
}

/// <summary>Everything the device keeps for offline play, written to one file beside the media it describes.</summary>
internal sealed class DownloadLedger
{
    /// <summary>The server the downloads are of, as <see cref="Session.SignedIn"/> identifies it.</summary>
    public string? Server { get; set; }

    public Dictionary<Guid, DownloadSettings> Settings { get; set; } = [];

    public List<DownloadRequest> Requests { get; set; } = [];

    public Dictionary<Guid, StoredTitle> Titles { get; set; } = [];
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, WriteIndented = false)]
[JsonSerializable(typeof(DownloadLedger))]
internal sealed partial class DownloadJson : JsonSerializerContext;
