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
        AppWindow.Changed += (_, _) => ApplyMinimumSize();
        AppWindow.Closing += (_, _) => placement.Save();

        session.PropertyChanged += OnSessionChanged;
        Show(session.Phase);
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

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSession.Phase)) Show(session.Phase);
    }

    private void Show(Phase phase)
    {
        switch (phase)
        {
            case Phase.Ready when session.SignedIn is { } signedIn:
                RootFrame.Navigate(typeof(ShellPage), new ShellViewModel(signedIn));
                break;
        }
        RootFrame.BackStack.Clear();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
