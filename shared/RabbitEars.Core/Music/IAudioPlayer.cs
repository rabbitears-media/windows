namespace RabbitEars.Core.Music;

/// <summary>
/// What plays the music: the platform's media player in the apps, a recorder in tests. Its events
/// are raised on the UI thread.
/// </summary>
public interface IAudioPlayer
{
    /// <summary>Loads a stream at a position, ready for Play or Pause.</summary>
    void Load(Uri stream, long positionMs);

    void Play();

    void Pause();

    void Seek(long positionMs);

    /// <summary>Lets the stream go: nothing plays until the next Load.</summary>
    void Stop();

    long PositionMs { get; }

    /// <summary>0 to 1.</summary>
    double Volume { get; set; }

    /// <summary>The position moved, as the player reports it while it plays and when it seeks.</summary>
    event Action? PositionChanged;

    /// <summary>The stream played to its end.</summary>
    event Action? Ended;

    /// <summary>The player could not play the stream, with its own reason.</summary>
    event Action<string>? Failed;
}
