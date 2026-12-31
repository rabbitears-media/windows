using RabbitEars.Api.Models;

namespace RabbitEars.Core.Playlists;

/// <summary>
/// The list whose rules are edited: a new playlist, made when the rules are saved; an existing
/// playlist; or a station's own playlist, through its owner. Each is made by a factory.
/// </summary>
public sealed record SmartRulesTarget
{
    private SmartRulesTarget()
    {
    }

    public required PlaylistKind Kind { get; init; }

    /// <summary>The playlist whose rules are edited; null for a new one.</summary>
    public Guid? PlaylistId { get; init; }

    /// <summary>The playlist's name, which an existing playlist's editor shows; a new one's was asked already.</summary>
    public string Name { get; init; } = "";

    /// <summary>Whether rules exist to read.</summary>
    public bool IsSmart { get; init; }

    public bool IsNew => PlaylistId is null;

    public bool IsStation { get; init; }

    /// <summary>The station whose playlist it is, for the question asked once its rules are saved.</summary>
    public Guid? StationId { get; init; }

    public static SmartRulesTarget ForNewPlaylist(string name, PlaylistKind kind) => new() { Kind = kind, Name = name };

    /// <exception cref="ArgumentException">The playlist has no id or a kind this client does not know.</exception>
    public static SmartRulesTarget ForPlaylist(Playlist playlist) => new()
    {
        Kind = playlist.Kind ?? throw new ArgumentException("The playlist has a kind this client does not know.", nameof(playlist)),
        PlaylistId = playlist.Id ?? throw new ArgumentException("The playlist has no id.", nameof(playlist)),
        Name = playlist.Name ?? "",
        IsSmart = playlist.Smart == true,
    };

    /// <exception cref="ArgumentException">The station has no playlist or a kind this client does not know.</exception>
    public static SmartRulesTarget ForStation(Station station) => new()
    {
        Kind = station.Kind ?? throw new ArgumentException("The station has a kind this client does not know.", nameof(station)),
        PlaylistId = station.PlaylistId ?? throw new ArgumentException("The station has no playlist.", nameof(station)),
        IsSmart = station.Smart == true,
        IsStation = true,
        StationId = station.Id,
    };
}
