using System.ComponentModel;
using RabbitEars.Core;
using RabbitEars.Core.Playback;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>
/// A station tuned in, full screen, with no pause or seek: what is on and its place in the
/// schedule, the station's identity while it is off the air, and the quality pill and Subtitles
/// above the bar opening their lists.
/// </summary>
public sealed partial class StationPlayerPage : PlaybackPage
{
    private Control? opener;

    public StationPlayerPage()
    {
        InitializeComponent();
        Sheet.LosingFocus += KeepFocusIn;
    }

    public StationPlayerViewModel ViewModel => (StationPlayerViewModel)Screen!;

    protected override MediaPlayerElement Surface => PlayerSurface;

    protected override UIElement Controls => ControlsLayer;

    protected override Control Anchor => ScheduleBar;

    protected override bool PanelOpen => Sheet.Visibility == Visibility.Visible;

    // A list goes back to the button that opened it.
    protected override Control ClosePanel()
    {
        Sheet.Visibility = Visibility.Collapsed;
        return opener ?? ScheduleBar;
    }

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

    private void OnPill(object sender, RoutedEventArgs e) => OpenSheet(QualityList, QualityChoices, PlayerMenus.Start(ViewModel.QualityOptions), PillButton);

    private void OnSubtitlesButton(object sender, RoutedEventArgs e) => OpenSheet(SubtitlesList, SubtitlesList, PlayerMenus.Start(ViewModel.SubtitleOptions), SubtitlesButton);

    private void OpenSheet(FrameworkElement list, ItemsControl choices, int start, Control from)
    {
        opener = from;
        SubtitlesList.Visibility = Show.If(ReferenceEquals(list, SubtitlesList));
        QualityList.Visibility = Show.If(ReferenceEquals(list, QualityList));
        Sheet.Visibility = Visibility.Visible;
        FocusRow(choices, start);
    }

    private void OnSubtitles(object sender, RoutedEventArgs e) => Chose(ViewModel.SelectSubtitlesCommand, sender);

    private void OnQuality(object sender, RoutedEventArgs e) => Chose(ViewModel.SelectQualityCommand, sender);

    // A pick closes the list, as the TV clients' do.
    private void Chose(System.Windows.Input.ICommand command, object sender)
    {
        command.Execute(((FrameworkElement)sender).Tag);
        ClosePanel().Focus(FocusState.Programmatic);
    }
}
