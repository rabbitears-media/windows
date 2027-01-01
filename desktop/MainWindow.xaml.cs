using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using RabbitEars.Core.Session;
using RabbitEars.Core.Shell;
using Windows.Graphics;

namespace RabbitEars.Desktop;

/// <summary>The one window: the root screen of the session's phase, and the app's foreground state.</summary>
public sealed partial class MainWindow : Window
{
    private const int MinimumWidth = 960;
    private const int MinimumHeight = 600;

    private readonly AppSession session;
    private readonly OverlappedPresenter presenter;
    private readonly WindowPlacement placement;
    private Type? shownPage;
    private object? shownKey;
    private bool visible = true;
    private bool? foreground;

    public MainWindow(AppSession session)
    {
        this.session = session;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        presenter = (OverlappedPresenter)AppWindow.Presenter;
        var scale = ApplyMinimumSize();
        placement = new WindowPlacement(AppWindow, presenter);
        if (!placement.Restore()) CenterOnPrimaryDisplay(scale);
        // Restoring may have moved the window to a display of another scale.
        ApplyMinimumSize();
        AppWindow.Changed += (_, _) =>
        {
            ApplyMinimumSize();
            UpdateForeground();
        };
        AppWindow.Closing += (_, _) => placement.Save();
        VisibilityChanged += (_, e) =>
        {
            visible = e.Visible;
            UpdateForeground();
        };

        session.PropertyChanged += OnSessionChanged;
        // Shown from launch, before App activates the window.
        foreground = true;
        session.SetForeground(true);
        Show();
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
    }

    /// <summary>The window fills its display without its title bar, as the player asks; false puts it back as it was.</summary>
    public bool FullScreen
    {
        get => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        set
        {
            if (value == FullScreen) return;
            AppTitleBar.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            // The window's own overlapped presenter comes back, which the placement and the minimum size follow.
            if (value) AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            else AppWindow.SetPresenter(presenter);
        }
    }

    /// <summary>
    /// The window shrinks to a small picture kept above every other window, Windows' compact overlay,
    /// as the player's picture in picture asks; false puts it back as it was.
    /// </summary>
    public bool PictureInPicture
    {
        get => AppWindow.Presenter.Kind == AppWindowPresenterKind.CompactOverlay;
        set
        {
            if (value == PictureInPicture) return;
            FullScreen = false;
            if (value) AppWindow.SetPresenter(AppWindowPresenterKind.CompactOverlay);
            else AppWindow.SetPresenter(presenter);
        }
    }

    private double ApplyMinimumSize()
    {
        var scale = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;
        var width = (int)(MinimumWidth * scale);
        var height = (int)(MinimumHeight * scale);
        if (presenter.PreferredMinimumWidth != width) presenter.PreferredMinimumWidth = width;
        if (presenter.PreferredMinimumHeight != height) presenter.PreferredMinimumHeight = height;
        return scale;
    }

    private void CenterOnPrimaryDisplay(double scale)
    {
        var area = DisplayArea.Primary.WorkArea;
        var width = Math.Min((int)(1280 * scale), area.Width);
        var height = Math.Min((int)(800 * scale), area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
    }

    // The session is in the foreground while the window is neither minimized nor hidden.
    private void UpdateForeground()
    {
        var shown = visible && presenter.State != OverlappedPresenterState.Minimized;
        if (shown == foreground) return;
        foreground = shown;
        session.SetForeground(shown);
    }

    // The phase moves first or last among the properties a phase shows, so any change re-picks the page.
    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The window is named for the server, as on macOS.
        if (e.PropertyName == nameof(AppSession.ServerName)) Title = AppTitle.Text = session.ServerName;
        Show();
    }

    private void Show()
    {
        if (Pick() is not { } picked) return;
        var (page, key) = picked;
        // The same page for the same view model stays as it is, as the Server page does through its warning.
        if (page == shownPage && ReferenceEquals(key, shownKey)) return;
        (shownPage, shownKey) = (page, key);
        // Phase pages take their view model as the parameter; the shell takes a new one per sign-in.
        RootFrame.Navigate(page, key switch
        {
            SignedIn signedIn => new ShellViewModel(signedIn, lists: true),
            VersionMismatch => session,
            _ => key,
        });
        foreach (var entry in RootFrame.BackStack) (entry.Parameter as IDisposable)?.Dispose();
        RootFrame.BackStack.Clear();
    }

    // The page of the session's phase and what identifies its view model; null while a phase's own is not yet set.
    private (Type Page, object Key)? Pick()
    {
        switch (session.Phase)
        {
            case Phase.Starting:
                return (typeof(StartingPage), session);
            case Phase.Server:
            case Phase.Unencrypted:
                return (typeof(ServerPage), session.Server);
            case Phase.SignIn when session.SignIn is { } signIn:
                return (typeof(SignInPage), signIn);
            case Phase.Join when session.Join is { } join:
                return (typeof(JoinPage), join);
            case Phase.Household when session.Household is { } household:
                return (typeof(HouseholdPage), household);
            case Phase.Who when session.Who is { } who:
                return (typeof(WhoPage), who);
            case Phase.Ready when session.SignedIn is { } signedIn:
                return (typeof(ShellPage), signedIn);
            case Phase.Mismatched when session.Mismatch is { } mismatch:
                return (typeof(MismatchPage), mismatch);
            case Phase.Unreachable:
                return (typeof(UnreachablePage), session);
            default:
                return null;
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
