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
    }

    public AppSession Session => App.Session;

    public LaunchProgress Launching => App.Session.Launching;

    public string LockGlyph(bool encrypted) => encrypted ? "\uE72E" : "\uE785";

    public Brush LockBrush(bool encrypted) => SessionLook.Fill(encrypted ? "#5BD47A" : "#FF6B6B");

    public string LockName(bool encrypted) => encrypted ? "Encrypted" : "Not encrypted";
}
