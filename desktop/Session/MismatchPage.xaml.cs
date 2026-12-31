using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>The server answered with what this build can't use: the mismatch, and Retry once either is updated.</summary>
public sealed partial class MismatchPage : SessionPage
{
    public MismatchPage()
    {
        InitializeComponent();
    }

    public AppSession ViewModel => (AppSession)Parameter!;
}
