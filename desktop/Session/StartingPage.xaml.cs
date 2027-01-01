using Microsoft.UI.Xaml.Media;
using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>The splash while a launch reads the stored session.</summary>
public sealed partial class StartingPage : SessionPage
{
    public StartingPage()
    {
        InitializeComponent();
    }

    public AppSession ViewModel => (AppSession)Parameter!;

    public static string LockGlyph(bool encrypted) => encrypted ? "\uE72E" : "\uE785";

    public static Brush LockBrush(bool encrypted) => SessionLook.Fill(encrypted ? "#5BD47A" : "#FF6B6B");

    public static string LockName(bool encrypted) => encrypted ? "Encrypted" : "Not encrypted";
}
