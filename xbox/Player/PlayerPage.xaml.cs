using System.ComponentModel;
using RabbitEars.Core;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playback;
using RabbitEars.Ui;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>
/// A movie, episode or YouTube video, full screen: the seek bar holds focus, A plays or pauses,
/// Left and Right skip by the profile's seconds and, held, scrub with a preview frame; Down opens
/// the Audio, Subtitles, Quality and Chapters panel.
/// </summary>
public sealed partial class PlayerPage : PlaybackPage
{
    private double? scrub;

    public PlayerPage()
    {
        InitializeComponent();
    }

    public PlayerViewModel ViewModel => (PlayerViewModel)Screen!;

    protected override MediaPlayerElement Surface => PlayerSurface;

    protected override UIElement Controls => ControlsLayer;

    protected override Control Anchor => SeekBar;

    protected override bool PanelOpen => Panel.Visibility == Visibility.Visible;

    protected override bool HoldsControls => base.HoldsControls || scrub is not null;

    private Button FirstTab => new[] { AudioTab, SubtitlesTab, QualityTab, ChaptersTab }.First(t => t.Visibility == Visibility.Visible);

    protected override void ClosePanel() => Panel.Visibility = Visibility.Collapsed;

    protected override bool ActsWhileFaded(VirtualKey key) => IsSelect(key) || IsLeft(key) || IsRight(key);

    protected override void Appear(ScreenViewModel screen)
    {
        // Ahead of x:Bind's own handler, so a control is still focused as it hides.
        ViewModel.PropertyChanged += Changed;
        base.Appear(screen);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= Changed;
        base.OnNavigatedFrom(e);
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

    private void OnSeekFocus(object sender, RoutedEventArgs e) => ClosePanel();

    private void OnSeekKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (IsDown(e.Key))
        {
            e.Handled = true;
            OpenPanel(FirstTab);
            return;
        }
        var step = IsLeft(e.Key) ? -1 : IsRight(e.Key) ? 1 : 0;
        if (step == 0) return;
        e.Handled = true;
        if (!e.KeyStatus.WasKeyDown)
        {
            (step < 0 ? ViewModel.SkipBackCommand : ViewModel.SkipForwardCommand).Execute(null);
            return;
        }
        // Held, it scrubs in steps of a 200th of the title, 10 s at least; the release seeks there.
        if (ViewModel.Duration <= 0) return;
        scrub = Math.Clamp((scrub ?? ViewModel.Position) + step * Math.Max(10, ViewModel.Duration / 200), 0, ViewModel.Duration);
        ShowPreview(scrub.Value);
    }

    private void OnSeekKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (scrub is not { } at || !(IsLeft(e.Key) || IsRight(e.Key))) return;
        scrub = null;
        Preview.Visibility = Visibility.Collapsed;
        ViewModel.Seek(at);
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
