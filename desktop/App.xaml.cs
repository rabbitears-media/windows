using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using RabbitEars.Core;
using RabbitEars.Core.Session;
using RabbitEars.Ui;
using RabbitEars.Windows;
using Windows.ApplicationModel;
using Windows.Security.ExchangeActiveSyncProvisioning;

namespace RabbitEars.Desktop;

public partial class App : Application
{
    // Reactivate runs on a background thread, so it reaches the window through its UI thread's queue.
    private static MainWindow? window;
    private static DispatcherQueue? dispatcher;

    public App()
    {
        InitializeComponent();
    }

    /// <summary>The one window, once launched.</summary>
    internal static MainWindow? Window => window;

    public static AppSession Session { get; } = new(
        new ClientInfo(ClientName.Windows, PackageVersion(), new EasClientDeviceInformation().SystemProductName),
        new WindowsStore());

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Art.Use(Session);
        window = new MainWindow(Session);
        dispatcher = DispatcherQueue.GetForCurrentThread();
        window.Activate();
        _ = Session.LaunchAsync();
    }

    // A second launch was redirected here.
    internal static void Reactivate() => dispatcher?.TryEnqueue(() => window?.BringToFront());

    private static string PackageVersion()
    {
        var v = Package.Current.Id.Version;
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }
}
