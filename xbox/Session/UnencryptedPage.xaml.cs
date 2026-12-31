using RabbitEars.Core.Session;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>The warning before a local server is used over plain http; Go back takes the focus first.</summary>
public sealed partial class UnencryptedPage : Page
{
    public UnencryptedPage()
    {
        InitializeComponent();
    }

    public ServerViewModel ViewModel { get; private set; } = null!;

    public string WarningTitle => ServerViewModel.WarningTitle;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ViewModel = (ServerViewModel)e.Parameter;
        base.OnNavigatedTo(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => TvFocus.Later(GoBackButton);
}
