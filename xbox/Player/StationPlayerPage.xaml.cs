using System.ComponentModel;
using RabbitEars.Core;
using RabbitEars.Core.Playback;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>
/// A station tuned in, full screen, with no pause or seek: what is on and its place in the
/// schedule, the station's identity while it is off the air, and Down for Subtitles and Quality.
/// </summary>
public sealed partial class StationPlayerPage : PlaybackPage
{
    public StationPlayerPage()
    {
        InitializeComponent();
    }

    public StationPlayerViewModel ViewModel => (StationPlayerViewModel)Screen!;

    protected override MediaPlayerElement Surface => PlayerSurface;

    protected override UIElement Controls => ControlsLayer;

    protected override Control Anchor => ScheduleBar;

    protected override bool PanelOpen => Panel.Visibility == Visibility.Visible;

    private Button FirstTab => SubtitlesTab.Visibility == Visibility.Visible ? SubtitlesTab : QualityTab;

    protected override void ClosePanel() => Panel.Visibility = Visibility.Collapsed;

    protected override void Appear(ScreenViewModel screen)
    {
        ViewModel.PropertyChanged += Changed;
        base.Appear(screen);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= Changed;
        base.OnNavigatedFrom(e);
    }

    // A failure takes focus as it shows; the bar takes it back as the controls return.
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StationPlayerViewModel.Failure)) FocusSoon(ViewModel.Failure is null ? ScheduleBar : FailureBack);
        else if (e.PropertyName == nameof(StationPlayerViewModel.OffAir) && !ViewModel.OffAir) FocusSoon(ScheduleBar);
    }

    private void OnBarFocus(object sender, RoutedEventArgs e) => ClosePanel();

    private void OnBarKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!IsDown(e.Key)) return;
        e.Handled = true;
        OpenPanel(FirstTab);
    }

    private void OnPill(object sender, RoutedEventArgs e) => OpenPanel(QualityTab);

    private void OpenPanel(Control tab)
    {
        Panel.Visibility = Visibility.Visible;
        FocusSoon(tab);
    }

    private void OnTab(object sender, RoutedEventArgs e)
    {
        SubtitlesList.Visibility = Show.If(ReferenceEquals(sender, SubtitlesTab));
        QualityList.Visibility = Show.If(ReferenceEquals(sender, QualityTab));
    }

    private void OnSubtitles(object sender, RoutedEventArgs e) => Chose(ViewModel.SelectSubtitlesCommand, sender);

    private void OnQuality(object sender, RoutedEventArgs e) => Chose(ViewModel.SelectQualityCommand, sender);

    private void Chose(System.Windows.Input.ICommand command, object sender)
    {
        command.Execute(((FrameworkElement)sender).Tag);
        ClosePanel();
        ScheduleBar.Focus(FocusState.Programmatic);
    }
}
