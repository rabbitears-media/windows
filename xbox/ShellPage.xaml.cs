using System.ComponentModel;
using RabbitEars.Core;
using RabbitEars.Core.Music;
using RabbitEars.Core.Shell;
using RabbitEars.Core.Together;
using RabbitEars.Ui;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>
/// The signed-in screen: Now Playing, the tabs and the profile along the top, the screen below; B
/// goes back. Each tab keeps a frame of its own, screens and history as they were left; a tab shows
/// once focus rests on it, and A on the tab shown starts it over.
/// </summary>
public sealed partial class ShellPage : ScreenPage
{
    private readonly DispatcherTimer toast = new() { Interval = TimeSpan.FromSeconds(4) };
    // Focus passing along the bar shows no tab before it rests on one, as on Roku.
    private readonly DispatcherTimer settle = new() { Interval = TimeSpan.FromSeconds(0.3) };
    private readonly Dictionary<Route, Frame> frames = [];
    private ShellNavigation? navigation;
    private ShellSection? tab;
    private Frame? shown;
    // A tab just shown from the bar: its screen's own first focus waits for the viewer to move down.
    private bool quiet;

    public ShellPage()
    {
        InitializeComponent();
        toast.Tick += (_, _) => HideToast();
        settle.Tick += (_, _) => Settled();
        Frames.GettingFocus += OnContentGettingFocus;
    }

    public ShellViewModel ViewModel => (ShellViewModel)Screen!;

    /// <summary>The profile's music player, which the Now Playing button follows.</summary>
    public MusicPlayer? Music => navigation?.Music.Player;

    /// <summary>The profile's Watch Together banner, made as it shows and gone with it; set before the page loads.</summary>
    public WatchTogetherBanner Banner { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        tab = ViewModel.Tabs[0];
        shown = Add(tab);
        navigation = new ShellNavigation(shown, App.Session, Pages.For);
        navigation.Start(tab.Route);
        SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
        Toasts.Shown += ShowToast;
        Banner = new WatchTogetherBanner(ViewModel.SignedIn);
        Banner.PropertyChanged += OnBannerChanged;
        _ = Banner.RefreshAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        SystemNavigationManager.GetForCurrentView().BackRequested -= OnBackRequested;
        settle.Stop();
        Toasts.Shown -= ShowToast;
        Banner.PropertyChanged -= OnBannerChanged;
        Banner.Dispose();
        navigation?.Close();
        base.OnNavigatedFrom(e);
    }

    private void OnBackRequested(object? sender, BackRequestedEventArgs e)
    {
        // A player handles its own Back, ending its session first.
        if (shown is not { CanGoBack: true } || shown.Content is PlaybackPage) return;
        e.Handled = true;
        navigation?.Back();
    }

    // Home is showing, so its tab is the one marked.
    private void OnTabsLoaded(object sender, RoutedEventArgs e) => Tabs.SelectedIndex = 0;

    // Focus moving along the bar moves the selection with it.
    private void OnTabSelected(object sender, SelectionChangedEventArgs e)
    {
        settle.Stop();
        if (Tabs.SelectedItem is ShellSection section && section != tab) settle.Start();
    }

    // Focus that left the bar before resting leaves the tab shown as it was.
    private void Settled()
    {
        settle.Stop();
        if (Tabs.SelectedItem is ShellSection section && FocusManager.GetFocusedElement() is ListViewItem item && ItemsControl.ItemsControlFromItemContainer(item) == Tabs)
            Show(section);
        else Tabs.SelectedItem = tab;
    }

    private void OnTabClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ShellSection section) return;
        if (section != tab) Show(section);
        else
        {
            navigation?.Start(section.Route);
            quiet = true;
        }
    }

    // The screen hidden stops following what it shows until its tab shows again.
    private void Show(ShellSection section)
    {
        settle.Stop();
        if (navigation is null || section == tab) return;
        (shown?.Content as ScreenPage)?.Screen?.Disappear();
        shown!.Visibility = Visibility.Collapsed;
        tab = section;
        Tabs.SelectedItem = section;
        if (frames.TryGetValue(section.Route, out var kept))
        {
            shown = kept;
            kept.Visibility = Visibility.Visible;
            navigation.Show(kept);
            if (kept.Content is ScreenPage page) _ = page.Screen?.AppearAsync();
        }
        else
        {
            shown = Add(section);
            navigation.Show(shown);
            navigation.Start(section.Route);
        }
        quiet = true;
    }

    private Frame Add(ShellSection section)
    {
        var frame = new Frame();
        frame.Navigating += OnContentNavigating;
        frame.Navigated += OnContentNavigated;
        Frames.Children.Add(frame);
        frames[section.Route] = frame;
        return frame;
    }

    private void OnContentGettingFocus(UIElement sender, GettingFocusEventArgs e)
    {
        if (e.FocusState != FocusState.Programmatic) quiet = false;
        else if (quiet) e.Cancel = true;
    }

    private void OnSwitchProfile(object sender, RoutedEventArgs e) => App.Session.SwitchProfileCommand.Execute(null);

    private void OnSettings(object sender, RoutedEventArgs e) => navigation?.Go(new SettingsRoute());

    private void OnSignOut(object sender, RoutedEventArgs e) => App.Session.SignOutCommand.Execute(null);

    private void OnNowPlaying(object sender, RoutedEventArgs e) => navigation?.Go(new NowPlayingRoute());

    // A screen left for another keeps where focus stood, for Back to put it there again.
    private void OnContentNavigating(object sender, NavigatingCancelEventArgs e)
    {
        if (e.NavigationMode == NavigationMode.New && ((Frame)sender).Content is ScreenPage page) ReturnFocus.Remember(page);
    }

    // A player covers the whole screen.
    private void OnContentNavigated(object sender, NavigationEventArgs e)
    {
        quiet = false;
        if (e.NavigationMode == NavigationMode.Back && e.Content is Page page && e.Parameter is ScreenViewModel screen) ReturnFocus.Restore(page, screen);
        var bar = e.Content is PlaybackPage ? Visibility.Collapsed : Visibility.Visible;
        TopBar.Visibility = bar;
        BannerHost.Visibility = bar;
    }

    // Why the banner's Join failed shows as the pages' messages do.
    private void OnBannerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WatchTogetherBanner.Error) && Banner.Error is { Length: > 0 } error) ShowToast(error);
    }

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
