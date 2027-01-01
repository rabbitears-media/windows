using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using RabbitEars.Core;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Session;
using RabbitEars.Ui;
using RabbitEars.Windows;
using Windows.ApplicationModel;
using Windows.Security.ExchangeActiveSyncProvisioning;
using Windows.Storage;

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
        new WindowsStore(),
        Path.Combine(ApplicationData.Current.LocalFolder.Path, "Replica"))
    {
        Downloads = new DownloadStore(Path.Combine(ApplicationData.Current.LocalFolder.Path, "Downloads")),
    };

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Art.Use(Session);
        Dim.Use(id => Session.Downloads?.Dims(id) == true);
        Session.Downloads!.Changed += Dim.Refresh;
        Session.Said += Toasts.Show;
        window = new MainWindow(Session);
        dispatcher = DispatcherQueue.GetForCurrentThread();
        window.Activate();
        // Held before the launch, which may pick the profile it names.
        _ = Session.OpenAsync(Program.LaunchLink());
        _ = Session.LaunchAsync();
    }

    // A second launch, perhaps of a link, was redirected here.
    internal static void Reactivate(string? link) => dispatcher?.TryEnqueue(() =>
    {
        window?.BringToFront();
        _ = Session.OpenAsync(link);
    });

    private static string PackageVersion()
    {
        var v = Package.Current.Id.Version;
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }
}
