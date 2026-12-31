using RabbitEars.Core;
using RabbitEars.Core.Shell;
using RabbitEars.Ui;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>The signed-in screen: the sections as tabs along the top, the screen below; B goes back.</summary>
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
        navigation = new ShellNavigation(ContentFrame, App.Session, Pages.For);
        navigation.Start(new HomeRoute());
        SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        SystemNavigationManager.GetForCurrentView().BackRequested -= OnBackRequested;
        navigation?.Close();
        base.OnNavigatedFrom(e);
    }

    private void OnBackRequested(object? sender, BackRequestedEventArgs e)
    {
        if (!ContentFrame.CanGoBack) return;
        e.Handled = true;
        navigation?.Back();
    }

    // Home is showing, so its tab is the one marked.
    private void OnTabsLoaded(object sender, RoutedEventArgs e) => Tabs.SelectedIndex = 0;

    private void OnTabClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ShellSection section) navigation?.Start(section.Route);
    }

    // Search and Settings are not tabs, so no tab stays marked while they show.
    private void OnSearch(object sender, RoutedEventArgs e)
    {
        Tabs.SelectedItem = null;
        navigation?.Start(new SearchRoute());
    }

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        Tabs.SelectedItem = null;
        navigation?.Start(new SettingsRoute());
    }
}
