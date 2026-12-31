using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core;
using RabbitEars.Core.Shell;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>The signed-in window: the sections in a sidebar, search above them, the screen beside.</summary>
public sealed partial class ShellPage : ScreenPage
{
    private ShellNavigation? navigation;

    public ShellPage()
    {
        InitializeComponent();
    }

    public ShellViewModel ViewModel => (ShellViewModel)Screen!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        navigation = new ShellNavigation(ContentFrame, ViewModel.SignedIn, Pages.For);
        navigation.Start(new HomeRoute());
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        navigation?.Close();
        base.OnNavigatedFrom(e);
    }

    private void OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.IsSettingsInvoked) navigation?.Start(new SettingsRoute());
        else if (args.InvokedItemContainer?.Tag is ShellSection section) navigation?.Start(section.Route);
    }

    private void OnBackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args) => navigation?.Back();

    private void OnSearch(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) =>
        navigation?.Go(new SearchRoute(args.QueryText));
}
