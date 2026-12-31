using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core;
using RabbitEars.Core.Playback;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>A live station, full window or full screen, with no pause or seek.</summary>
public sealed partial class StationPlayerPage : ScreenPage
{
    private readonly PlayerHost host;

    public StationPlayerPage()
    {
        InitializeComponent();
        host = new PlayerHost(this, PlayerSurface, Controls, FullScreenIcon);
    }

    public StationPlayerViewModel ViewModel => (StationPlayerViewModel)Screen!;

    protected override Task AppearAsync(ScreenViewModel screen) => host.StartAsync(ViewModel);

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _ = host.LeaveAsync();
        base.OnNavigatedFrom(e);
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        host.Poke();
        e.Handled = host.Key(e.Key);
    }

    private void ToggleFullScreen(object sender, RoutedEventArgs e) => host.ToggleFullScreen();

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
