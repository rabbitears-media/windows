using System.ComponentModel;
using RabbitEars.Core;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playback;
using RabbitEars.Ui;
using Windows.Media.Playback;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>
/// A movie, episode or YouTube video, full screen: the seek bar holds focus and A plays or pauses.
/// Left and Right scrub as the TV clients do, paused, with the preview frame over the target: A
/// plays from there, B goes back. The triggers scrub as Rewind and Fast forward, the bumpers skip.
/// Down opens the Audio, Subtitles, Quality and Chapters panel.
/// </summary>
public sealed partial class PlayerPage : PlaybackPage
{
    private bool asking;

    public PlayerPage()
    {
        InitializeComponent();
        PreviewKeyDown += OnMediaKeyDown;
        PreviewKeyUp += OnMediaKeyUp;
    }

    public PlayerViewModel ViewModel => (PlayerViewModel)Screen!;

    /// <summary>Made as the screen appears, before the page loads.</summary>
    public PlayerScrub Scrub { get; private set; } = null!;

    protected override MediaPlayerElement Surface => PlayerSurface;

    protected override UIElement Controls => ControlsLayer;

    protected override Control Anchor => SeekBar;

    protected override bool PanelOpen => Panel.Visibility == Visibility.Visible;

    protected override bool HoldsControls => base.HoldsControls || Scrub.IsScrubbing || asking;

    private Button FirstTab => new[] { AudioTab, SubtitlesTab, QualityTab, ChaptersTab }.First(t => t.Visibility == Visibility.Visible);

    protected override void ClosePanel() => Panel.Visibility = Visibility.Collapsed;

    protected override bool ActsWhileFaded(VirtualKey key) =>
        IsSelect(key) || IsLeft(key) || IsRight(key) || Trigger(key) is not null || Bumper(key) is not null;

    /// <summary>The triggers are the TV remotes' Rewind and Fast forward.</summary>
    private static ScrubDirection? Trigger(VirtualKey key) => key switch
    {
        VirtualKey.GamepadLeftTrigger => ScrubDirection.Back,
        VirtualKey.GamepadRightTrigger => ScrubDirection.Forward,
        _ => null,
    };

    /// <summary>The bumpers skip by the profile's seconds, as Roku's Replay does back.</summary>
    private static ScrubDirection? Bumper(VirtualKey key) => key switch
    {
        VirtualKey.GamepadLeftShoulder => ScrubDirection.Back,
        VirtualKey.GamepadRightShoulder => ScrubDirection.Forward,
        _ => null,
    };

    // As the TV clients' media keys: from the controls or Skip, not from a panel, a prompt or Up next.
    private bool TakesMediaKeys => ControlsLayer.Visibility == Visibility.Visible && !PanelOpen && !asking;

    protected override void Appear(ScreenViewModel screen)
    {
        // Ahead of x:Bind's own handler, so a control is still focused as it hides.
        ViewModel.PropertyChanged += Changed;
        Scrub = new PlayerScrub(ViewModel, App.Session.SignedIn!.Time);
        Scrub.PropertyChanged += Scrubbed;
        base.Appear(screen);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= Changed;
        Scrub.PropertyChanged -= Scrubbed;
        base.OnNavigatedFrom(e);
        // After the session ends, so a scrub under way stops its scan and plays nothing.
        Scrub.Cancel();
    }

    /// <summary>B cancels a scrub before anything else it does.</summary>
    protected override void GoBack()
    {
        if (!Scrub.Cancel()) base.GoBack();
    }

    // A prompt takes focus as it shows and gives it back to the seek bar as it goes; so does Skip.
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.HandoffText):
                FocusSoon(ViewModel.HandoffText is null ? SeekBar : MoveHereButton);
                break;
            case nameof(PlayerViewModel.Failure):
                FocusSoon(ViewModel.Failure is null ? SeekBar : FailureBack);
                break;
            case nameof(PlayerViewModel.ShowsUpNext):
                if (!ViewModel.ShowsUpNext) ShowControls();
                FocusSoon(ViewModel.ShowsUpNext ? PlayNowButton : SeekBar);
                break;
            case nameof(PlayerViewModel.SkipLabel):
                if (ViewModel.SkipLabel is not null && !PanelOpen) FocusSoon(SkipButton);
                else if (ViewModel.SkipLabel is null && SkipButton.FocusState != FocusState.Unfocused) FocusSoon(SeekBar);
                break;
        }
    }

    private void OnFailureBack(object sender, RoutedEventArgs e) => BackOut();

    /// <summary>B and the failure's Back: while others still watch together, it asks first, Keep Watching by default and on B.</summary>
    protected override async void BackOut()
    {
        if (asking) return;
        if (ViewModel.Together?.StillWatching is not { } text)
        {
            base.BackOut();
            return;
        }
        asking = true;
        var dialog = new ContentDialog
        {
            Title = "Leaving the player",
            Content = text,
            CloseButtonText = "Keep Watching",
            PrimaryButtonText = "Leave Watch Together",
            SecondaryButtonText = "End for All",
            DefaultButton = ContentDialogButton.Close,
        };
        var answer = await dialog.ShowAsync();
        asking = false;
        // End for All stops this device's sync first, so the close that follows leaves nothing more to send.
        if (answer == ContentDialogResult.Secondary) ViewModel.Together?.EndForAllCommand.Execute(null);
        if (answer != ContentDialogResult.None) base.BackOut();
    }

    private void OnSeekFocus(object sender, RoutedEventArgs e) => ClosePanel();

    // Before the seek bar's own handling, so A while scrubbing plays from the target instead of toggling; a held key's repeats are left to the scan.
    private void OnSeekKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Scrub.IsScrubbing && (IsSelect(e.Key) || IsUp(e.Key) || IsDown(e.Key)))
        {
            e.Handled = true;
            if (IsSelect(e.Key)) Scrub.Confirm();
            return;
        }
        if (IsDown(e.Key))
        {
            e.Handled = true;
            OpenPanel(FirstTab);
            return;
        }
        var direction = IsLeft(e.Key) ? ScrubDirection.Back : IsRight(e.Key) ? ScrubDirection.Forward : (ScrubDirection?)null;
        if (direction is not { } d) return;
        e.Handled = true;
        if (!e.KeyStatus.WasKeyDown) Scrub.Press(d);
    }

    private void OnSeekKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (IsLeft(e.Key) || IsRight(e.Key)) Scrub.Release();
    }

    private void OnMediaKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || !TakesMediaKeys) return;
        if (Trigger(e.Key) is { } scrub)
        {
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown) Scrub.Press(scrub, media: true);
        }
        else if (Bumper(e.Key) is { } skip)
        {
            e.Handled = true;
            Skip(skip);
        }
    }

    private void OnMediaKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (Trigger(e.Key) is not null) Scrub.Release();
    }

    // A skip while scrubbing would move the paused player under the target; the scrub owns the position then.
    private void Skip(ScrubDirection direction)
    {
        if (Scrub.IsScrubbing) return;
        if (direction == ScrubDirection.Back) ViewModel.SkipBackCommand.Execute(null);
        else ViewModel.SkipForwardCommand.Execute(null);
    }

    /// <summary>
    /// The media remote's keys come through the system's media commands, as presses without a
    /// release: Rewind and Fast forward scrub, Previous (Replay) skips back, and Play or Pause while
    /// scrubbing plays from the target or holds there.
    /// </summary>
    protected override void Attached(MediaPlayer player)
    {
        var commands = player.CommandManager;
        commands.RewindBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        commands.FastForwardBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        commands.PreviousBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        commands.RewindReceived += (_, e) => e.Handled = OnRemote(() => Tap(ScrubDirection.Back));
        commands.FastForwardReceived += (_, e) => e.Handled = OnRemote(() => Tap(ScrubDirection.Forward));
        commands.PreviousReceived += (_, e) => e.Handled = OnRemote(() => Skip(ScrubDirection.Back));
        commands.PlayReceived += (_, e) => e.Handled = Scrub.IsScrubbing && OnRemote(() => Scrub.Confirm());
        commands.PauseReceived += (_, e) => e.Handled = Scrub.IsScrubbing && OnRemote(() => Scrub.Confirm(paused: true));
    }

    private void Tap(ScrubDirection direction)
    {
        Scrub.Press(direction, media: true);
        Scrub.Release();
    }

    // The commands arrive off the UI thread.
    private bool OnRemote(Action press)
    {
        _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
        {
            if (!TakesMediaKeys) return;
            ShowControls();
            press();
        });
        return true;
    }

    private void Scrubbed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(PlayerScrub.Target) or nameof(PlayerScrub.IsScrubbing))) return;
        if (!Scrub.IsScrubbing || ViewModel.Duration <= 0)
        {
            Preview.Visibility = Visibility.Collapsed;
            return;
        }
        ShowPreview(Scrub.Target);
        Canvas.SetLeft(OriginMark, Scrub.Origin / ViewModel.Duration * SeekTrack.ActualWidth - OriginMark.Width / 2);
    }

    private void ShowPreview(double seconds)
    {
        var frame = ViewModel.PreviewFrame(seconds);
        if ((PreviewImage.Source as BitmapImage)?.UriSource != frame) PreviewImage.Source = frame is null ? null : new BitmapImage(frame);
        PreviewImage.Visibility = Show.Some(frame);
        PreviewChapter.Text = ViewModel.PreviewChapter(seconds) ?? "";
        PreviewTime.Text = TimeText.Clock(seconds);
        var track = SeekTrack.ActualWidth;
        Canvas.SetLeft(Preview, Math.Clamp(seconds / ViewModel.Duration * track - Preview.Width / 2, 0, Math.Max(0, track - Preview.Width)));
        Preview.Visibility = Visibility.Visible;
    }

    private void OnPill(object sender, RoutedEventArgs e) => OpenPanel(QualityTab);

    private void OpenPanel(Control tab)
    {
        Panel.Visibility = Visibility.Visible;
        FocusSoon(tab);
    }

    private void OnTab(object sender, RoutedEventArgs e)
    {
        AudioList.Visibility = Show.If(ReferenceEquals(sender, AudioTab));
        SubtitlesList.Visibility = Show.If(ReferenceEquals(sender, SubtitlesTab));
        QualityList.Visibility = Show.If(ReferenceEquals(sender, QualityTab));
        ChaptersList.Visibility = Show.If(ReferenceEquals(sender, ChaptersTab));
    }

    private void OnAudio(object sender, RoutedEventArgs e) => Chose(ViewModel.SelectAudioCommand, sender);

    private void OnSubtitles(object sender, RoutedEventArgs e) => Chose(ViewModel.SelectSubtitlesCommand, sender);

    private void OnQuality(object sender, RoutedEventArgs e) => Chose(ViewModel.SelectQualityCommand, sender);

    private void OnChapter(object sender, RoutedEventArgs e) => Chose(ViewModel.SeekToChapterCommand, sender);

    // A choice closes the panel, as the Apple players' menus do.
    private void Chose(System.Windows.Input.ICommand command, object sender)
    {
        command.Execute(((FrameworkElement)sender).Tag);
        ClosePanel();
        SeekBar.Focus(FocusState.Programmatic);
    }
}
