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
    public LaunchSplash()
    {
        InitializeComponent();
        Lift.Completed += (_, _) =>
        {
            if (!Launching.Covering) Cover.Visibility = Visibility.Collapsed;
        };
        Loaded += (_, _) => Follow();
        Launching.PropertyChanged += OnLaunchingChanged;
    }

    public AppSession Session => App.Session;

    public LaunchProgress Launching => App.Session.Launching;

    public string LockGlyph(bool encrypted) => encrypted ? "\uE72E" : "\uE785";

    public Brush LockBrush(bool encrypted) => SessionLook.Fill(encrypted ? "#5BD47A" : "#FF6B6B");

    public string LockName(bool encrypted) => encrypted ? "Encrypted" : "Not encrypted";

    private void OnLaunchingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LaunchProgress.Covering)) Follow();
        else if (e.PropertyName == nameof(LaunchProgress.Rows) && Launching.Slid) Slide.Begin();
    }

    private void Follow()
    {
        if (Launching.Covering)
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
