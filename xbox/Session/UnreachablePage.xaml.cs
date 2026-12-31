using System.Windows.Input;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>The stored server did not answer; the session is kept for Try again.</summary>
public sealed partial class UnreachablePage : Page
{
    public UnreachablePage()
    {
        InitializeComponent();
    }

    public ICommand Retry => App.Session.LaunchCommand;

    public ICommand SignOut => App.Session.SignOutCommand;

    private void OnLoaded(object sender, RoutedEventArgs e) => TvFocus.Later(RetryButton);
}
