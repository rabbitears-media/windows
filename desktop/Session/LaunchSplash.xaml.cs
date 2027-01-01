using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>
/// Covers a launch, and each start of browsing after it, until the screen beneath is ready: the
/// brand, the server it opens and the work under way, as <see cref="LaunchProgress"/> paces it.
/// </summary>
public sealed partial class LaunchSplash : UserControl
{
    private bool up;

    public LaunchSplash()
    {
        InitializeComponent();
        Lift.Completed += (_, _) =>
        {
            if (!Up) Cover.Visibility = Visibility.Collapsed;
        };
        Loaded += (_, _) => Follow();
        Launching.PropertyChanged += OnLaunchingChanged;
        Session.PropertyChanged += OnSessionChanged;
    }

    public AppSession Session => App.Session;

    public LaunchProgress Launching => App.Session.Launching;

    public double ServerOpacity(bool hasRows) => hasRows ? 1 : 0;

    public Visibility ShowRows(bool hasRows, bool held, Phase phase) => hasRows && !Held(held, phase) ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ShowHeld(bool held, Phase phase) => Held(held, phase) ? Visibility.Visible : Visibility.Collapsed;

    public string LockGlyph(bool encrypted) => encrypted ? "\uE72E" : "\uE785";

    public Brush LockBrush(bool encrypted) => SessionLook.Fill(encrypted ? "#5BD47A" : "#FF6B6B");

    public string LockName(bool encrypted) => encrypted ? "Encrypted" : "Not encrypted";

    // A retry launches again, which shows its rows until it holds the library again.
    private static bool Held(bool held, Phase phase) => held && phase == Phase.Unreachable;

    // A library held for an update keeps the splash up, as its Try Again and Sign out are on it.
    private bool Up => Launching.Covering || Held(Session.LibraryHeld, Session.Phase);

    private void OnLaunchingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LaunchProgress.Covering)) Follow();
        else if (e.PropertyName == nameof(LaunchProgress.Rows) && Launching.Slid) Slide.Begin();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSession.LibraryHeld) or nameof(AppSession.Phase)) Follow();
    }

    private void Follow()
    {
        if (Up == up) return;
        up = Up;
        if (up)
        {
            Lift.Stop();
            Cover.Visibility = Visibility.Visible;
            Cover.IsHitTestVisible = true;
            Arrive.Begin();
        }
        else
        {
            // What it bares takes the input while it fades.
            Cover.IsHitTestVisible = false;
            Lift.Begin();
        }
    }
}
