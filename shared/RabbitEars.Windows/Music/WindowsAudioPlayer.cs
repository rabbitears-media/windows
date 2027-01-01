using System.ComponentModel;
using System.Runtime.InteropServices.WindowsRuntime;
using RabbitEars.Core.Music;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace RabbitEars.Windows.Music;

/// <summary>
/// The music's audio on Windows.Media.Playback.MediaPlayer, and the system's media transport
/// controls (media keys, Windows' media flyout, the Xbox guide) once attached to the player. Make
/// it on the UI thread: its events are raised there.
/// </summary>
public sealed class WindowsAudioPlayer : IAudioPlayer, IDisposable
{
    private readonly MediaPlayer media = new() { AudioCategory = MediaPlayerAudioCategory.Media, AutoPlay = false };
    private readonly SynchronizationContext ui = SynchronizationContext.Current
        ?? throw new InvalidOperationException("Make the audio player on the UI thread.");

    // While the player plays this samples its position twice a second; the session's own PositionChanged covers seeks.
    private readonly Timer clock;
    private MusicPlayer? player;
    private Func<string, CancellationToken, Task<byte[]>>? artwork;
    private string? shownArtwork;
    private double sentPosition;

    public WindowsAudioPlayer()
    {
        clock = new Timer(_ => Raise(PositionChanged));
        media.CommandManager.IsEnabled = false;
        media.MediaEnded += OnEnded;
        media.MediaFailed += OnFailed;
        media.PlaybackSession.PositionChanged += OnPosition;
        media.PlaybackSession.PlaybackStateChanged += OnState;
    }

    public event Action? PositionChanged;

    public event Action? Ended;

    public event Action<string>? Failed;

    public long PositionMs => (long)media.PlaybackSession.Position.TotalMilliseconds;

    public double Volume
    {
        get => media.Volume;
        set => media.Volume = value;
    }

    public void Load(Uri stream, long positionMs) =>
        media.Source = new MediaPlaybackItem(MediaSource.CreateFromUri(stream), TimeSpan.FromMilliseconds(positionMs));

    public void Play() => media.Play();

    public void Pause() => media.Pause();

    public void Seek(long positionMs) => media.PlaybackSession.Position = TimeSpan.FromMilliseconds(positionMs);

    public void Stop()
    {
        media.Pause();
        media.Source = null;
    }

    /// <summary>
    /// Hands the system's transport controls to <paramref name="music"/>, which plays through this,
    /// and shows its song there; <paramref name="art"/> fetches artwork bytes with the device's
    /// token, as ArtworkCache.GetAsync does.
    /// </summary>
    public void Attach(MusicPlayer music, Func<string, CancellationToken, Task<byte[]>> art)
    {
        player = music;
        artwork = art;
        var controls = media.SystemMediaTransportControls;
        controls.IsEnabled = true;
        controls.IsPlayEnabled = controls.IsPauseEnabled = controls.IsStopEnabled = true;
        controls.IsNextEnabled = controls.IsPreviousEnabled = true;
        controls.ButtonPressed += OnButton;
        controls.PlaybackPositionChangeRequested += OnSeekRequested;
        controls.ShuffleEnabledChangeRequested += OnShuffleRequested;
        controls.AutoRepeatModeChangeRequested += OnRepeatRequested;
        music.PropertyChanged += OnMusicChanged;
        Show(null);
    }

    private void OnButton(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        RemoteButton? button = args.Button switch
        {
            SystemMediaTransportControlsButton.Play => RemoteButton.Play,
            SystemMediaTransportControlsButton.Pause => RemoteButton.Pause,
            SystemMediaTransportControlsButton.Stop => RemoteButton.Stop,
            SystemMediaTransportControlsButton.Next => RemoteButton.Next,
            SystemMediaTransportControlsButton.Previous => RemoteButton.Previous,
            _ => null,
        };
        if (button is { } pressed) Post(() => _ = player?.HandleAsync(pressed));
    }

    private void OnSeekRequested(SystemMediaTransportControls sender, PlaybackPositionChangeRequestedEventArgs args) =>
        Post(() => player?.Seek(args.RequestedPlaybackPosition.TotalSeconds));

    private void OnShuffleRequested(SystemMediaTransportControls sender, ShuffleEnabledChangeRequestedEventArgs args) =>
        Post(() => player?.SetShuffle(args.RequestedShuffleEnabled));

    private void OnRepeatRequested(SystemMediaTransportControls sender, AutoRepeatModeChangeRequestedEventArgs args) =>
        Post(() => player?.SetRepeat(args.RequestedAutoRepeatMode switch
        {
            MediaPlaybackAutoRepeatMode.Track => RepeatMode.One,
            MediaPlaybackAutoRepeatMode.List => RepeatMode.All,
            _ => RepeatMode.Off,
        }));

    private void OnMusicChanged(object? sender, PropertyChangedEventArgs e) => Show(e.PropertyName);

    /// <summary>Keeps the system's controls true to the player: what plays, its state and timeline.</summary>
    private void Show(string? changed)
    {
        if (player is not { } music) return;
        var controls = media.SystemMediaTransportControls;
        if (!music.HasSong)
        {
            controls.PlaybackStatus = MediaPlaybackStatus.Closed;
            controls.DisplayUpdater.ClearAll();
            controls.DisplayUpdater.Update();
            shownArtwork = null;
            return;
        }
        controls.PlaybackStatus = music.IsPlaying ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
        controls.ShuffleEnabled = music.Shuffled;
        controls.AutoRepeatMode = music.Repeat switch
        {
            RepeatMode.One => MediaPlaybackAutoRepeatMode.Track,
            RepeatMode.All => MediaPlaybackAutoRepeatMode.List,
            _ => MediaPlaybackAutoRepeatMode.None,
        };
        if (changed is null or nameof(MusicPlayer.Title) or nameof(MusicPlayer.Artist) or nameof(MusicPlayer.Album) or nameof(MusicPlayer.Artwork))
        {
            var display = controls.DisplayUpdater;
            display.Type = MediaPlaybackType.Music;
            display.MusicProperties.Title = music.Title;
            display.MusicProperties.Artist = music.Artist;
            display.MusicProperties.AlbumTitle = music.Album;
            if (music.Artwork != shownArtwork)
            {
                shownArtwork = music.Artwork;
                display.Thumbnail = null;
                if (music.Artwork is { } url) _ = ShowArtworkAsync(url);
            }
            display.Update();
        }
        // The system runs the time on at the rate shown, so only a change or a jump (a seek) is sent.
        var jumped = Math.Abs(music.Position - sentPosition) > 2;
        if (changed is null or nameof(MusicPlayer.IsPlaying) or nameof(MusicPlayer.Duration) || (changed == nameof(MusicPlayer.Position) && jumped))
        {
            sentPosition = music.Position;
            controls.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
            {
                StartTime = TimeSpan.Zero,
                MinSeekTime = TimeSpan.Zero,
                Position = TimeSpan.FromSeconds(music.Position),
                EndTime = TimeSpan.FromSeconds(music.Duration),
                MaxSeekTime = TimeSpan.FromSeconds(music.Duration),
            });
        }
        else if (changed == nameof(MusicPlayer.Position) && music.IsPlaying)
        {
            sentPosition = music.Position;
        }
    }

    private async Task ShowArtworkAsync(string url)
    {
        if (artwork is null) return;
        try
        {
            var bytes = await artwork(url, CancellationToken.None);
            if (url != shownArtwork) return;
            var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var display = media.SystemMediaTransportControls.DisplayUpdater;
            display.Thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
            display.Update();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Without art the controls still show the song.
        }
    }

    private void OnEnded(MediaPlayer sender, object args) => Raise(Ended);

    private void OnFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
        Post(() => Failed?.Invoke($"{args.Error}: {args.ErrorMessage}"));

    private void OnPosition(MediaPlaybackSession sender, object args) => Raise(PositionChanged);

    private void OnState(MediaPlaybackSession sender, object args)
    {
        var playing = sender.PlaybackState == MediaPlaybackState.Playing;
        clock.Change(playing ? TimeSpan.FromMilliseconds(500) : Timeout.InfiniteTimeSpan, playing ? TimeSpan.FromMilliseconds(500) : Timeout.InfiniteTimeSpan);
        Raise(PositionChanged);
    }

    private void Raise(Action? handler) => Post(() => handler?.Invoke());

    private void Post(Action action) => ui.Post(_ => action(), null);

    public void Dispose()
    {
        clock.Dispose();
        media.MediaEnded -= OnEnded;
        media.MediaFailed -= OnFailed;
        media.PlaybackSession.PositionChanged -= OnPosition;
        media.PlaybackSession.PlaybackStateChanged -= OnState;
        if (player is not null)
        {
            player.PropertyChanged -= OnMusicChanged;
            var controls = media.SystemMediaTransportControls;
            controls.ButtonPressed -= OnButton;
            controls.PlaybackPositionChangeRequested -= OnSeekRequested;
            controls.ShuffleEnabledChangeRequested -= OnShuffleRequested;
            controls.AutoRepeatModeChangeRequested -= OnRepeatRequested;
            controls.DisplayUpdater.ClearAll();
            controls.IsEnabled = false;
        }
        media.Dispose();
    }
}
