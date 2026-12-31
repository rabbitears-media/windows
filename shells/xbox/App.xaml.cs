using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox
{
    sealed partial class App : Application
    {
        public App()
        {
            InitializeComponent();

            // The gamepad drives the page as key events, with no cursor.
            RequiresPointerMode = ApplicationRequiresPointerMode.WhenRequested;

            // Xbox scales XAML 2x by default; the page lays itself out at 1920x1080.
            ApplicationViewScaling.TrySetDisableLayoutScaling(true);

            // Read when the WebView2 starts, the only way to pass browser
            // arguments through the WinUI 2 control. The bundled page is plain
            // http so it may load the server's http LAN media; treating its
            // origin as secure gives it a secure context all the same. AudioVideoTracks
            // exposes the audioTracks the page picks a direct-played file's audio with.
            Environment.SetEnvironmentVariable(
                "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
                "--unsafely-treat-insecure-origin-as-secure=" + MainPage.Origin +
                " --autoplay-policy=no-user-gesture-required" +
                " --enable-blink-features=AudioVideoTracks");
            Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "FF1C1C1E");
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            var frame = Window.Current.Content as Frame;
            if (frame == null)
            {
                frame = new Frame();
                Window.Current.Content = frame;
            }
            if (e.PrelaunchActivated) return;
            if (frame.Content == null) frame.Navigate(typeof(MainPage), e.Arguments);
            ApplicationView.PreferredLaunchWindowingMode = ApplicationViewWindowingMode.FullScreen;
            ApplicationView.GetForCurrentView().TryEnterFullScreenMode();
            Window.Current.Activate();
        }
    }
}
