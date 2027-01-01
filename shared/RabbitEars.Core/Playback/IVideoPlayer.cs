namespace RabbitEars.Core.Playback;

/// <summary>Where the platform player is, as it reports it.</summary>
public enum PlayerState
{
    Idle,
    Opening,
    Buffering,
    Playing,
    Paused,
}

/// <summary>
/// A stream for the platform player to load. The URL carries its own authorization: the player
/// adds no headers to it or to a sidecar's.
/// </summary>
/// <param name="StartMs">Where to start; a live stream starts at its live edge instead.</param>
/// <param name="Bitrate">The negotiated variant's bits per second, the HLS variant to start on.</param>
/// <param name="Adaptive">The player may move between the HLS variants; false holds it to the one at Bitrate.</param>
/// <param name="Title">What the system's media controls name.</param>
/// <param name="Artwork">The server-relative poster the system's media controls show, fetched with the device's token.</param>
/// <param name="StopOnly">A station: the system's media controls offer only Stop, as play and pause cannot stop its clock.</param>
public sealed record PlayerSource(Uri Url, bool Hls, long StartMs, bool Live, long Bitrate, bool Adaptive, string Title, string? Subtitle,
    string? Artwork, bool StopOnly);

/// <summary>What the player measures for the throughput report; a rung is null until an HLS variant plays.</summary>
public sealed record PlayerTelemetry(long MeasuredBitrate, long BufferMs, int? RungHeight, long? RungBitrate);

/// <summary>The decoders a device has beyond the H.264, AAC and MP3 every Windows plays.</summary>
public sealed record DecoderSupport(bool Hevc, bool Ac3, bool Eac3, bool Opus, bool Flac);

/// <summary>
/// The platform video player the view models drive. Every event is raised on the thread the view
/// model attached it on, the UI thread in the apps.
/// </summary>
public interface IVideoPlayer
{
    PlayerState State { get; }

    long PositionMs { get; }

    /// <summary>The loaded stream's length; null until known, and for a live stream.</summary>
    long? DurationMs { get; }

    /// <summary>0 to 1.</summary>
    double Volume { get; set; }

    /// <summary>Silent whatever the volume.</summary>
    bool Muted { get; set; }

    /// <summary>The player's own clock: raised while it plays, a few times a second at most, and after a seek.</summary>
    event Action<long>? PositionChanged;

    event Action<PlayerState>? StateChanged;

    /// <summary>The stream played to its end.</summary>
    event Action? Ended;

    /// <summary>The player could not play the stream, with its own error text.</summary>
    event Action<string>? Failed;

    /// <summary>A sidecar ShowSubtitles named could not be read.</summary>
    event Action<Uri>? SubtitlesFailed;

    /// <summary>The system's media controls asked to skip ahead, or back for false.</summary>
    event Action<bool>? SkipRequested;

    /// <summary>The system's media controls asked to stop.</summary>
    event Action? StopRequested;

    /// <summary>Which decoders the device has; probed once per launch.</summary>
    Task<DecoderSupport> ProbeDecodersAsync();

    /// <summary>Loads source in place of what was loaded, paused at its start until Play.</summary>
    void Open(PlayerSource source);

    /// <summary>Unloads the stream.</summary>
    void Close();

    void Play();

    void Pause();

    void Seek(long ms);

    /// <summary>
    /// On a file played whole, plays its audio track at index of count in stream order; a file the
    /// platform lists with another number of tracks keeps its default.
    /// </summary>
    void SelectAudio(int index, int count);

    /// <summary>Shows the sidecar at this URL, or none; a sidecar not shown before is loaded first.</summary>
    void ShowSubtitles(Uri? sidecar);

    PlayerTelemetry Telemetry();
}
