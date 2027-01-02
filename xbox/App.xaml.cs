using System.ComponentModel;
using RabbitEars.Core;
using RabbitEars.Core.Session;
using RabbitEars.Core.Shell;
using RabbitEars.Ui;
using RabbitEars.Windows;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Security.ExchangeActiveSyncProvisioning;
using Windows.Storage;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace RabbitEars.Xbox;

public sealed partial class App : Application
{
    private readonly Frame root = new();
    private Type? shownPage;
    private object? shownModel;

    public App()
    {
        // SQLite's own temporary files go where an app container may write, before any connection opens.
        SQLitePCL.Batteries_V2.Init();
        SQLitePCL.raw.sqlite3_win32_set_directory(2, ApplicationData.Current.TemporaryFolder.Path);
        InitializeComponent();
        // What took the app down, kept in the app's own folder: nothing else survives the crash.
        UnhandledException += (_, e) => Crashed(e.Exception);
        // The controller drives focus; there is no cursor.
        RequiresPointerMode = ApplicationRequiresPointerMode.WhenRequested;
        // Live updates and polls run only while the app is in the foreground.
        EnteredBackground += (_, _) => Session.SetForeground(false);
        Suspending += (_, _) => Session.SetForeground(false);
        LeavingBackground += (_, _) => Session.SetForeground(true);
        Resuming += (_, _) => Session.SetForeground(true);
    }

    // The replica is rebuilt from the server whenever it is missing, so it lives with caches, as on the Apple TV.
    public static AppSession Session { get; } = new(
        new ClientInfo(ClientName.Xbox, PackageVersion(), new EasClientDeviceInformation().SystemProductName),
        new WindowsStore(),
        Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "Replica"));

    private static void Crashed(Exception e) => File.AppendAllText(
        Path.Combine(ApplicationData.Current.LocalFolder.Path, "crash.log"), $"{DateTimeOffset.UtcNow:o} {e}\n\n");

    // A failure here leaves the system's splash up with no unhandled exception raised, so it is logged here.
    protected override void OnLaunched(LaunchActivatedEventArgs e)
    {
        try
        {
            Launch(e);
        }
        catch (Exception failure)
        {
            Crashed(failure);
            throw;
        }
    }

    private void Launch(LaunchActivatedEventArgs e)
    {
        // Xbox scales XAML 2x by default; the app lays itself out at 1920x1080 effective pixels.
        ApplicationViewScaling.TrySetDisableLayoutScaling(true);
        if (Window.Current.Content is null)
        {
            Art.Use(Session);
            Session.Said += Toasts.Show;
            // The splash covers the root screen, which is made beneath it.
            Window.Current.Content = new Grid { Children = { root, new LaunchSplash() } };
            Session.Launching.PropertyChanged += OnLaunchingChanged;
            Covered();
            Session.PropertyChanged += OnSessionChanged;
            SystemNavigationManager.GetForCurrentView().BackRequested += (_, b) => b.Handled = b.Handled || Back();
            // A keyboard's Escape is Back wherever nothing nearer took it.
            Window.Current.Content.KeyDown += (_, k) => k.Handled = k.Key == VirtualKey.Escape && Back();
            Show();
        }
        if (e.PrelaunchActivated) return;
        ApplicationView.GetForCurrentView().TryEnterFullScreenMode();
        Window.Current.Activate();
        Session.SetForeground(true);
        if (Session.Phase == Phase.Starting) _ = Session.LaunchAsync();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The view model of the phase shown can be replaced without the phase changing.
        if (e.PropertyName is nameof(AppSession.Phase) or nameof(AppSession.SignIn) or nameof(AppSession.Link)
            or nameof(AppSession.Household) or nameof(AppSession.Who) or nameof(AppSession.SignedIn) or nameof(AppSession.Mismatch))
            Show();
    }

    private void OnLaunchingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LaunchProgress.Covering)) Covered();
    }

    /// <summary>
    /// The controller reaches nothing beneath the splash; once it lifts, focus goes to the screen it
    /// bares unless that screen has already taken it.
    /// </summary>
    private void Covered()
    {
        var covering = Session.Launching.Covering;
        root.IsEnabled = !covering;
        if (!covering && FocusManager.GetFocusedElement() is null && FocusManager.FindFirstFocusableElement(root) is Control first)
            first.Focus(FocusState.Programmatic);
    }

    // The root screen of the phase, with its view model when it has one.
    private void Show()
    {
        switch (Session.Phase)
        {
            case Phase.Starting: Show(typeof(StartingPage), null); break;
            case Phase.Server: Show(typeof(ServerPage), Session.Server); break;
            case Phase.Unencrypted: Show(typeof(UnencryptedPage), Session.Server); break;
            case Phase.SignIn when Session.SignIn is { } signIn: Show(typeof(SignInPage), signIn); break;
            case Phase.Link when Session.Link is { } link: Show(typeof(LinkPage), link); break;
            case Phase.Household when Session.Household is { } household: Show(typeof(HouseholdPage), household); break;
            case Phase.Who when Session.Who is { } who: Show(typeof(WhoPage), who); break;
            case Phase.Ready when Session.SignedIn is { } signedIn: Show(typeof(ShellPage), signedIn); break;
            case Phase.Mismatched when Session.Mismatch is { } mismatch: Show(typeof(MismatchedPage), mismatch); break;
            case Phase.Unreachable: Show(typeof(UnreachablePage), null); break;
        }
    }

    private void Show(Type page, object? model)
    {
        if (page == shownPage && ReferenceEquals(model, shownModel)) return;
        (shownPage, shownModel) = (page, model);
        root.Navigate(page, model is SignedIn signedIn ? new ShellViewModel(signedIn) : model);
        foreach (var entry in root.BackStack) (entry.Parameter as IDisposable)?.Dispose();
        root.BackStack.Clear();
    }

    private bool Back() => root.Content is ShellPage shell && shell.Back() || GoBack();

    // Back on a root page that has somewhere to go back to; the signed-in shell handles its own.
    private static bool GoBack()
    {
        switch (Session.Phase)
        {
            case Phase.Unencrypted:
                Session.Server.DeclineCommand.Execute(null);
                return true;
            case Phase.Link when Session.Link is { } link:
                link.ChangeServerCommand.Execute(null);
                return true;
            case Phase.SignIn when Session.SignIn is { } signIn:
                if (signIn.Step == SignInStep.Password) signIn.UseCodeCommand.Execute(null);
                else signIn.BackToSignInCommand.Execute(null);
                return true;
            case Phase.Who when Session.Who is { PinProfile: not null } who:
                who.CancelPinCommand.Execute(null);
                return true;
            default:
                return false;
        }
    }

    private static string PackageVersion()
    {
        var v = Package.Current.Id.Version;
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }
}
