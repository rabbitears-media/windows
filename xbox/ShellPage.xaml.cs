using RabbitEars.Core;
using RabbitEars.Core.Music;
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
    private readonly DispatcherTimer toast = new() { Interval = TimeSpan.FromSeconds(4) };
    private ShellNavigation? navigation;

    public ShellPage()
    {
        InitializeComponent();
        toast.Tick += (_, _) => HideToast();
        ContentFrame.Navigated += OnContentNavigated;
    }

    public ShellViewModel ViewModel => (ShellViewModel)Screen!;

    /// <summary>The profile's music player, which the Now Playing button follows.</summary>
    public MusicPlayer? Music => navigation?.Music.Player;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        navigation = new ShellNavigation(ContentFrame, App.Session, Pages.For);
        navigation.Start(new HomeRoute());
        SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
        Toasts.Shown += ShowToast;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        SystemNavigationManager.GetForCurrentView().BackRequested -= OnBackRequested;
        Toasts.Shown -= ShowToast;
        navigation?.Close();
        base.OnNavigatedFrom(e);
    }

    private void OnBackRequested(object? sender, BackRequestedEventArgs e)
    {
        // A player handles its own Back, ending its session first.
        if (!ContentFrame.CanGoBack || ContentFrame.Content is PlaybackPage) return;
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

    private void OnNowPlaying(object sender, RoutedEventArgs e) => navigation?.Go(new NowPlayingRoute());

    // A player covers the whole screen.
    private void OnContentNavigated(object sender, NavigationEventArgs e) =>
        TopBar.Visibility = e.Content is PlaybackPage ? Visibility.Collapsed : Visibility.Visible;

    private void ShowToast(string text)
    {
        ToastText.Text = text;
        Toast.Visibility = Visibility.Visible;
        toast.Stop();
        toast.Start();
    }

    private void HideToast()
    {
        toast.Stop();
        Toast.Visibility = Visibility.Collapsed;
    }
}
