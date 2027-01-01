using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using RabbitEars.Api.Models;
using RabbitEars.Core;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Playback;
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
        // What took the app down, kept where Troubleshooting's folder is: nothing else survives the crash.
        UnhandledException += (_, e) => File.AppendAllText(
            Path.Combine(ApplicationData.Current.LocalFolder.Path, "crash.log"), $"{DateTimeOffset.UtcNow:o} {e.Message}\n{e.Exception}\n\n");
    }

    /// <summary>The one window, once launched.</summary>
    internal static MainWindow? Window => window;

    public static AppSession Session { get; } = new(
        new ClientInfo(ClientName.Windows, PackageVersion(), new EasClientDeviceInformation().SystemProductName),
        new WindowsStore(),
        Path.Combine(ApplicationData.Current.LocalFolder.Path, "Replica"))
    {
        Downloads = new DownloadStore(Path.Combine(ApplicationData.Current.LocalFolder.Path, "Downloads")) { Snapshot = DownloadSnapshotAsync },
    };

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Art.Use(Session);
        Dim.Use(id => Session.Downloads?.Dims(id) == true, id => Session.Downloads?.Mark(id));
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

    /// <summary>What downloads are prepared for: this PC's decoders and the display its window is on, read on the window's thread.</summary>
    private static async Task<CapabilitySnapshot> DownloadSnapshotAsync()
    {
        var facts = new TaskCompletionSource<DeviceFacts>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queued = dispatcher?.TryEnqueue(() =>
        {
            try
            {
                facts.SetResult(Display.Facts(window!.AppWindow));
            }
            catch (Exception e)
            {
                facts.SetException(e);
            }
        });
        if (queued != true) throw new InvalidOperationException("The window is closed.");
        return Capabilities.Snapshot(await DeviceSnapshot.Decoders(), await facts.Task, false, QualityChoice.Original);
    }

    private static string PackageVersion()
    {
        var v = Package.Current.Id.Version;
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }
}
