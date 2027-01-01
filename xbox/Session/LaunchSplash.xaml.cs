using System.ComponentModel;
using RabbitEars.Core.Session;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace RabbitEars.Xbox;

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

    public Brush LockBrush(bool encrypted) =>
        new SolidColorBrush(encrypted ? Color.FromArgb(0xFF, 0x5B, 0xD4, 0x7A) : Color.FromArgb(0xFF, 0xFF, 0x6B, 0x6B));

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
