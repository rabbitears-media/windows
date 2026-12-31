using System.ComponentModel;
using RabbitEars.Core;
using RabbitEars.Core.Session;
using RabbitEars.Core.Shell;
using RabbitEars.Ui;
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
    private readonly Frame root = new();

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
        if (Window.Current.Content is null)
        {
            Art.Use(Session);
            Window.Current.Content = root;
            Session.PropertyChanged += OnSessionChanged;
            Show(Session.Phase);
        }
        if (e.PrelaunchActivated) return;
        ApplicationView.GetForCurrentView().TryEnterFullScreenMode();
        Window.Current.Activate();
        if (Session.Phase == Phase.Starting) _ = Session.LaunchAsync();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSession.Phase)) Show(Session.Phase);
    }

    // The root screen of each phase.
    private void Show(Phase phase)
    {
        switch (phase)
        {
            case Phase.Ready when Session.SignedIn is { } signedIn:
                root.Navigate(typeof(ShellPage), new ShellViewModel(signedIn));
                break;
        }
        root.BackStack.Clear();
    }

    private static string PackageVersion()
    {
        var v = Package.Current.Id.Version;
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }
}
