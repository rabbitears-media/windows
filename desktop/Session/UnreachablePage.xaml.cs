using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>The stored server did not answer; Retry launches again, Sign out forgets it.</summary>
public sealed partial class UnreachablePage : SessionPage
{
    public UnreachablePage()
    {
        InitializeComponent();
    }

    public AppSession ViewModel => (AppSession)Parameter!;
}
