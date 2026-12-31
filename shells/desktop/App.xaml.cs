using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace RabbitEars;

public partial class App : Application
{
    // Reactivate runs on a background thread, so it reaches the window through its UI thread's queue.
    private static MainWindow? window;
    private static DispatcherQueue? dispatcher;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        window = new MainWindow();
        dispatcher = DispatcherQueue.GetForCurrentThread();
        window.Activate();
    }

    // A second launch was redirected here.
    internal static void Reactivate() => dispatcher?.TryEnqueue(() => window?.BringToFront());
}
