using System.Windows.Input;
using RabbitEars.Core.Session;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>The server answered with what this build can't use, or refused this build as too old.</summary>
public sealed partial class MismatchedPage : Page
{
    public MismatchedPage()
    {
        InitializeComponent();
    }

    public VersionMismatch Mismatch { get; private set; } = null!;

    public ICommand Retry => App.Session.LaunchCommand;

    public ICommand SignOut => App.Session.SignOutCommand;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        Mismatch = (VersionMismatch)e.Parameter;
        base.OnNavigatedTo(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => TvFocus.Later(RetryButton);
}
