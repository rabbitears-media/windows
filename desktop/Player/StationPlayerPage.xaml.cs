using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.System.Power;
using RabbitEars.Core;
using RabbitEars.Core.Playback;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>A live station, full window or full screen, with no pause or seek; it tunes in again as the PC wakes.</summary>
public sealed partial class StationPlayerPage : ScreenPage
{
    private readonly PlayerHost host;

    public StationPlayerPage()
    {
        InitializeComponent();
        host = new PlayerHost(this, PlayerSurface, Controls, FullScreenIcon, PictureIcon);
    }

    public StationPlayerViewModel ViewModel => (StationPlayerViewModel)Screen!;

    protected override void Appear(ScreenViewModel screen)
    {
        PowerManager.SystemSuspendStatusChanged += OnPower;
        _ = host.StartAsync(ViewModel);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        PowerManager.SystemSuspendStatusChanged -= OnPower;
        _ = host.LeaveAsync();
        base.OnNavigatedFrom(e);
    }

    // Every wake raises AutoResume, one the user woke also ManualResume after it: only the first retunes.
    private void OnPower(object? sender, object e)
    {
        if (PowerManager.SystemSuspendStatus == SystemSuspendStatus.AutoResume) DispatcherQueue.TryEnqueue(ViewModel.Resume);
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        host.Poke();
        if (!PlayerHost.Modified) e.Handled = host.Key(e.Key);
    }

    private void ToggleFullScreen(object sender, RoutedEventArgs e) => host.ToggleFullScreen();

    private void TogglePictureInPicture(object sender, RoutedEventArgs e) => host.TogglePictureInPicture();

    private void Cast(object sender, RoutedEventArgs e) => host.Cast((FrameworkElement)sender);

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void SelectQuality(object sender, ItemClickEventArgs e)
    {
        QualityFlyout.Hide();
        ViewModel.SelectQualityCommand.Execute(e.ClickedItem);
    }

    private void SelectSubtitles(object sender, ItemClickEventArgs e)
    {
        SubtitleFlyout.Hide();
        ViewModel.SelectSubtitlesCommand.Execute(e.ClickedItem);
    }
}
