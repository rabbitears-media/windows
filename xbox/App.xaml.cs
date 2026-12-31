using RabbitEars.Core;
using RabbitEars.Core.Session;
using RabbitEars.Windows;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Security.ExchangeActiveSyncProvisioning;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

public sealed partial class App : Application
{
    public App()
    {
        InitializeComponent();
        // The controller drives focus; there is no cursor.
        RequiresPointerMode = ApplicationRequiresPointerMode.WhenRequested;
    }

    public static AppSession Session { get; } = new(
        new ClientInfo(ClientName.Xbox, PackageVersion(), new EasClientDeviceInformation().SystemProductName),
        new WindowsStore());

    protected override void OnLaunched(LaunchActivatedEventArgs e)
    {
        // Xbox scales XAML 2x by default; the app lays itself out at 1920x1080 effective pixels.
        ApplicationViewScaling.TrySetDisableLayoutScaling(true);
        if (Window.Current.Content is not Frame frame)
        {
            frame = new Frame();
            Window.Current.Content = frame;
        }
        if (e.PrelaunchActivated) return;
        if (frame.Content is null)
        {
            frame.Navigate(typeof(MainPage));
            _ = Session.LaunchAsync();
        }
        ApplicationView.GetForCurrentView().TryEnterFullScreenMode();
        Window.Current.Activate();
    }

    private static string PackageVersion()
    {
        var v = Package.Current.Id.Version;
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }
}
