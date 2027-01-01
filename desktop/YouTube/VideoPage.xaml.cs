using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core;
using RabbitEars.Core.Together;
using RabbitEars.Core.YouTube;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class VideoPage : ScreenPage
{
    public VideoPage()
    {
        InitializeComponent();
    }

    public VideoViewModel ViewModel => (VideoViewModel)Screen!;

    /// <summary>Watch Together on the video: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
    public TitleTogether Together { get; private set; } = null!;

    protected override void Appear(ScreenViewModel screen)
    {
        if (App.Window is { } window) ViewModel.Attach(DeviceSnapshot.For(App.Session.SignedIn!, Display.Facts(window.AppWindow)));
        Together = new TitleTogether(App.Session.SignedIn!, ViewModel.VideoId);
        _ = Together.AppearAsync();
        base.Appear(screen);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Together.Disappear();
        Together.Dispose();
    }

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    // Watch Together has its own button here; Start over and Dismiss hide while watching together.
    private void OpenMore(object sender, RoutedEventArgs e) =>
        _ = AddMenu.ShowMoreAsync(this, (FrameworkElement)sender, new VideoRoute(ViewModel.VideoId), inProgress: Together.InSync ? false : null);
}
