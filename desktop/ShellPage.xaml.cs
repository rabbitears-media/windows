using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core;
using RabbitEars.Core.Music;
using RabbitEars.Core.Shell;
using RabbitEars.Core.Together;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>The signed-in window: the sections in a sidebar, search above them, the screen beside.</summary>
public sealed partial class ShellPage : ScreenPage
{
    private static readonly TimeSpan ToastTime = TimeSpan.FromSeconds(4);

    private readonly DispatcherQueueTimer toastTimer;
    private readonly Scrub miniSeek;
    private ShellNavigation? navigation;

    public ShellPage()
    {
        InitializeComponent();
        toastTimer = DispatcherQueue.CreateTimer();
        toastTimer.Interval = ToastTime;
        toastTimer.IsRepeating = false;
        toastTimer.Tick += (_, _) => Toast.IsOpen = false;
        miniSeek = new Scrub(MiniSeek, seconds => Music?.Seek(seconds));
        // Mouse buttons 4 and 5 go back and forward over whatever is under the pointer, which may take the press itself.
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnPointerPressed), true);
    }

    public ShellViewModel ViewModel => (ShellViewModel)Screen!;

    /// <summary>The profile's music player, which the mini player shows; set before the page loads.</summary>
    public MusicPlayer? Music { get; private set; }

    /// <summary>The profile's Watch Together banner, made as it shows and gone with it; set before the page loads.</summary>
    public WatchTogetherBanner Banner { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ContentFrame.Navigated += OnContentNavigated;
        navigation = new ShellNavigation(ContentFrame, App.Session, Pages.For);
        navigation.Changed += OnHistoryChanged;
        Music = navigation.Music.Player;
        Music.PropertyChanged += OnMusicChanged;
        Toasts.Shown += ShowToast;
        Banner = new WatchTogetherBanner(ViewModel.SignedIn);
        Banner.PropertyChanged += OnBannerChanged;
        _ = Banner.RefreshAsync();
        navigation.Show(new HomeRoute());
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        Toasts.Shown -= ShowToast;
        Banner.PropertyChanged -= OnBannerChanged;
        Banner.Dispose();
        if (Music is not null) Music.PropertyChanged -= OnMusicChanged;
        toastTimer.Stop();
        navigation?.Close();
        base.OnNavigatedFrom(e);
    }

    // A player fills the window: the sidebar and the mini player go while it shows.
    private void OnContentNavigated(object sender, NavigationEventArgs e)
    {
        var player = e.Content is PlayerPage or StationPlayerPage;
        Navigation.IsPaneVisible = !player;
        Dock.Visibility = player ? Visibility.Collapsed : Visibility.Visible;
        BannerHost.Visibility = player ? Visibility.Collapsed : Visibility.Visible;
    }

    // Why the banner's Join failed shows as the pages' messages do.
    private void OnBannerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WatchTogetherBanner.Error) && Banner.Error is { Length: > 0 } error) ShowToast(error);
    }

    private void OnMusicChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Music is not { } music) return;
        if (e.PropertyName is nameof(MusicPlayer.Position) or nameof(MusicPlayer.Duration))
            miniSeek.Follow(music.Position, music.Duration);
        // Why a screen's Play played nothing shows as the pages' messages do.
        else if (e.PropertyName == nameof(MusicPlayer.Alert) && music.Alert is { Length: > 0 } alert)
        {
            ShowToast(alert);
            music.DismissAlert();
        }
    }

    private void ShowToast(string text)
    {
        Toast.Message = text;
        Toast.IsOpen = true;
        toastTimer.Stop();
        toastTimer.Start();
    }

    private void OpenNowPlaying(object sender, RoutedEventArgs e) => navigation?.Go(new NowPlayingRoute());

    private void OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.IsSettingsInvoked) navigation?.Show(new SettingsRoute());
        else if (args.InvokedItemContainer?.Tag is ShellSection section) navigation?.Show(section.Route);
        else if (Destination(args.InvokedItemContainer?.Tag) is { } route) navigation?.Show(route);
    }

    // The back button and the sidebar follow the history, whichever way it moved.
    private void OnHistoryChanged()
    {
        if (navigation?.History is not { } history) return;
        Navigation.IsBackEnabled = history.CanGoBack;
        var section = history.Section;
        Navigation.SelectedItem = section is SettingsRoute
            ? Navigation.SettingsItem
            : (object?)ViewModel.Sections.FirstOrDefault(s => s.Route == section)
                ?? Navigation.FooterMenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => Destination(i.Tag) == section);
    }

    /// <summary>Whether the window takes navigation, which a player covering it does not.</summary>
    private bool Browsing => navigation is { History.PlayerShown: false };

    private static Route? Destination(object? tag) => tag switch
    {
        "stations" => new StationsRoute(),
        "playlists" => new PlaylistsRoute(),
        "favorites" => new FavoritesRoute(),
        "collections" => new CollectionsRoute(),
        _ => null,
    };

    private void OnFind(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        SearchBox.Focus(FocusState.Keyboard);
        args.Handled = true;
    }

    private void OnBackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args) => navigation?.Back();

    private void OnBackKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!Browsing) return;
        navigation?.Back();
        args.Handled = true;
    }

    private void OnForwardKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!Browsing) return;
        navigation?.Forward();
        args.Handled = true;
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!Browsing) return;
        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        if (kind == PointerUpdateKind.XButton1Pressed) navigation?.Back();
        else if (kind == PointerUpdateKind.XButton2Pressed) navigation?.Forward();
        else return;
        e.Handled = true;
    }

    private void OnSearch(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) =>
        navigation?.Go(new SearchRoute(args.QueryText));
}
