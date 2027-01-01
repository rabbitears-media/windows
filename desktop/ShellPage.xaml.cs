using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;
using RabbitEars.Core.Shell;
using RabbitEars.Core.Together;
using RabbitEars.Ui;
using FontFamily = Microsoft.UI.Xaml.Media.FontFamily;
using FontWeights = Microsoft.UI.Text.FontWeights;
using PointerUpdateKind = Microsoft.UI.Input.PointerUpdateKind;
using VirtualKey = Windows.System.VirtualKey;
using VirtualKeyModifiers = Windows.System.VirtualKeyModifiers;

namespace RabbitEars.Desktop;

/// <summary>The signed-in window: the sections in a sidebar, search above them, the screen beside.</summary>
public sealed partial class ShellPage : ScreenPage
{
    private static readonly TimeSpan ToastTime = TimeSpan.FromSeconds(4);

    private readonly DispatcherQueueTimer toastTimer;
    private readonly Scrub miniSeek;
    private ShellNavigation? navigation;
    private TitleBar? titleBar;
    private bool shortcutsOpen;
    private PictureInPictureWindow? overlay;
    private (PlaybackViewModel Player, PlayerOutput Output)? returned;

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
        // Keys with no VirtualKey name: Ctrl+, (OEM comma) and ? (Shift+OEM 2).
        AddAccelerator((VirtualKey)188, VirtualKeyModifiers.Control, OnSettingsKey);
        AddAccelerator((VirtualKey)191, VirtualKeyModifiers.Shift, OnShortcuts);
    }

    private void AddAccelerator(VirtualKey key, VirtualKeyModifiers modifiers, Action<KeyboardAccelerator, KeyboardAcceleratorInvokedEventArgs> invoked)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (sender, args) => invoked(sender, args);
        KeyboardAccelerators.Add(accelerator);
    }

    public ShellViewModel ViewModel => (ShellViewModel)Screen!;

    /// <summary>Puts the shell's Back and pane toggle in the window's title bar, until the shell is navigated from.</summary>
    internal void Attach(TitleBar bar)
    {
        titleBar = bar;
        bar.BackRequested += OnBackRequested;
        bar.PaneToggleRequested += OnPaneToggleRequested;
        UpdateTitleBar();
    }

    private void Detach()
    {
        if (titleBar is not { } bar) return;
        titleBar = null;
        bar.BackRequested -= OnBackRequested;
        bar.PaneToggleRequested -= OnPaneToggleRequested;
        bar.IsBackButtonVisible = bar.IsPaneToggleButtonVisible = false;
    }

    // The title bar's buttons go with the sidebar while a player fills the window.
    private void UpdateTitleBar()
    {
        if (titleBar is not { } bar) return;
        bar.IsBackButtonVisible = bar.IsPaneToggleButtonVisible = Navigation.IsPaneVisible;
        bar.IsBackButtonEnabled = navigation?.CanGoBack == true;
    }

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
        ViewModel.Sidebar.CollectionChanged += OnSidebarChanged;
        App.Session.PropertyChanged += OnSessionChanged;
        _ = FollowLinkAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.Sidebar.CollectionChanged -= OnSidebarChanged;
        App.Session.PropertyChanged -= OnSessionChanged;
        Toasts.Shown -= ShowToast;
        Banner.PropertyChanged -= OnBannerChanged;
        Banner.Dispose();
        if (Music is not null) Music.PropertyChanged -= OnMusicChanged;
        Detach();
        toastTimer.Stop();
        navigation?.Close();
        navigation = null;
        EndOverlay();
        base.OnNavigatedFrom(e);
    }

    /// <summary>A player page's picture in picture: the player plays on in its own window while this one goes back; false when it is not set aside.</summary>
    internal bool SetAside(PlaybackViewModel player, PlayerOutput output)
    {
        if (navigation is null) return false;
        navigation.SetAside();
        if (navigation.History.Aside?.Screen != player) return false;
        overlay = new PictureInPictureWindow(player, output, ReturnAside, CloseOverlay);
        return true;
    }

    /// <summary>The platform player picture in picture handed back with player, for its page to show.</summary>
    internal PlayerOutput? TakeReturned(PlaybackViewModel player)
    {
        if (returned is not { } back || back.Player != player) return null;
        returned = null;
        return back.Output;
    }

    // Back to window: the player shows here again over the page in view, on the platform player it plays on.
    private void ReturnAside()
    {
        if (overlay is not { } shown || navigation is null) return;
        overlay = null;
        returned = (shown.Player, shown.Release());
        navigation.Return();
        App.Window?.BringToFront();
    }

    // Closing picture in picture is the player's Back: while others still watch together it asks first, here.
    private async void CloseOverlay()
    {
        if (overlay is not { } closing) return;
        if (!closing.Shut && closing.Player is PlayerViewModel video)
        {
            App.Window?.BringToFront();
            if (!await PlayerHost.ConfirmLeaveAsync(XamlRoot, video)) return;
        }
        if (overlay == closing) navigation?.EndAside();
    }

    // The player set aside has ended, by its window, by itself, for another player or music, or with the shell.
    private void EndOverlay()
    {
        if (overlay is not { } ended) return;
        overlay = null;
        _ = ended.EndAsync();
    }

    // A player fills the window: the sidebar and the mini player go while it shows.
    private void OnContentNavigated(object sender, NavigationEventArgs e)
    {
        var player = e.Content is PlayerPage or StationPlayerPage;
        Navigation.IsPaneVisible = !player;
        Dock.Visibility = player ? Visibility.Collapsed : Visibility.Visible;
        BannerHost.Visibility = player ? Visibility.Collapsed : Visibility.Visible;
        UpdateTitleBar();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSession.PendingLink)) _ = FollowLinkAsync();
    }

    // A link's details or player replace a player covering the window; what the profile can't see leaves the screen as it is.
    private async Task FollowLinkAsync()
    {
        if (navigation is null || App.Session.TakeLink() is not { } link) return;
        Route? route;
        try
        {
            route = await link.RouteAsync(ViewModel.SignedIn, CancellationToken.None);
        }
        catch (Exception failure)
        {
            ShowToast(ScreenViewModel.Describe(failure));
            return;
        }
        if (navigation is null) return;
        if (route is null)
        {
            ShowToast("Not available");
            return;
        }
        if (navigation.History.PlayerShown) navigation.Back();
        navigation.Go(route);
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
        // A station's bar shows where it is and does not seek.
        else if (e.PropertyName == nameof(MusicPlayer.Tuned)) MiniSeek.IsEnabled = !music.Tuned;
        // Why a screen's Play played nothing shows as the pages' messages do.
        else if (e.PropertyName == nameof(MusicPlayer.Alert) && music.Alert is { Length: > 0 } alert)
        {
            ShowToast(alert);
            music.DismissAlert();
        }
        // Video and music share the speakers: music playing ends the video set aside, as on macOS.
        else if (e.PropertyName == nameof(MusicPlayer.IsPlaying) && music.IsPlaying && navigation?.History.Aside is not null)
            navigation.EndAside();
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
        if (args.InvokedItemContainer?.Tag is ShellSection section) navigation?.Show(section.Route);
        else if (args.InvokedItemContainer?.Tag is SidebarList list) navigation?.Show(list.Route);
    }

    // The back button and the sidebar follow the history, whichever way it moved; a section with no row, as Settings, marks none.
    private void OnHistoryChanged()
    {
        if (navigation?.History is not { } history) return;
        if (history.Aside is null) EndOverlay();
        UpdateTitleBar();
        var section = history.Section;
        Navigation.SelectedItem = ViewModel.Sidebar.FirstOrDefault(o => o is ShellSection s ? s.Route == section : o is SidebarList l && l.Route == section);
        GoHomeIfGone();
    }

    private void OnSidebarChanged(object? sender, NotifyCollectionChangedEventArgs e) => GoHomeIfGone();

    // A playlist or station in view that the sidebar no longer lists has been deleted: Home shows instead, as on macOS.
    private void GoHomeIfGone()
    {
        if (Browsing && ViewModel.Vanished(navigation?.History.Section) is { } home) navigation?.Show(home);
    }

    // Right-click or Shift+F10 on a sidebar playlist opens the playlist's More, as on a tile; a station has no menu.
    private async void OnSidebarMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        if (!Browsing || ItemOf(e.OriginalSource) is not { Tag: SidebarList { Route: PlaylistRoute } list } item) return;
        e.Handled = true;
        var pointed = e.TryGetPosition(item, out var point);
        await PlaylistMenu.ShowAsync(this, ViewModel.ReadMenuAsync(list), item, pointed ? point : null, () => Task.CompletedTask);
    }

    private static NavigationViewItem? ItemOf(object source)
    {
        for (var node = source as DependencyObject; node is not null; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
            if (node is NavigationViewItem item) return item;
        return null;
    }

    /// <summary>Whether the window takes navigation, which a player covering it does not.</summary>
    private bool Browsing => navigation is { History.PlayerShown: false };

    private void OnFind(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!Browsing) return;
        SearchBox.Focus(FocusState.Keyboard);
        args.Handled = true;
    }

    private void OnRefresh(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!Browsing || navigation?.History.Current is not { } visit) return;
        _ = visit.Screen.ReloadAsync();
        args.Handled = true;
    }

    // Ctrl+1 to Ctrl+6; a section the profile lacks takes no key.
    private void OnNumber(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!Browsing || ViewModel.Numbered(sender.Key - VirtualKey.Number0) is not { } section) return;
        navigation?.Show(section);
        args.Handled = true;
    }

    private void OnSettingsKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!Browsing) return;
        navigation?.Show(new SettingsRoute());
        args.Handled = true;
    }

    // "?" typed into a text field stays text.
    private void OnShortcuts(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!Browsing || shortcutsOpen) return;
        if (sender.Key != VirtualKey.F1 && FocusManager.GetFocusedElement(XamlRoot) is TextBox or PasswordBox or RichEditBox) return;
        args.Handled = true;
        _ = ShowShortcutsAsync();
    }

    private async Task ShowShortcutsAsync()
    {
        shortcutsOpen = true;
        try
        {
            await new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Keyboard shortcuts",
                Content = ShortcutList(Shortcuts.Groups),
                CloseButtonText = "Done",
                DefaultButton = ContentDialogButton.Close,
            }.ShowAsync();
        }
        finally
        {
            shortcutsOpen = false;
        }
    }

    private static StackPanel ShortcutList(IReadOnlyList<ShortcutGroup> groups)
    {
        var list = new StackPanel { Spacing = 16, MinWidth = 320 };
        foreach (var group in groups)
        {
            var rows = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var i = 0; i < group.Rows.Count; i++)
            {
                rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var keys = new TextBlock { Text = group.Rows[i].Keys, FontFamily = new FontFamily("Consolas") };
                var does = new TextBlock { Text = group.Rows[i].Does };
                Grid.SetRow(keys, i);
                Grid.SetRow(does, i);
                Grid.SetColumn(does, 1);
                rows.Children.Add(keys);
                rows.Children.Add(does);
            }
            list.Children.Add(new StackPanel
            {
                Spacing = 8,
                Children = { new TextBlock { Text = group.Title, FontWeight = FontWeights.SemiBold }, rows },
            });
        }
        return list;
    }

    private void OnBackRequested(TitleBar sender, object args) => navigation?.Back();

    private void OnPaneToggleRequested(TitleBar sender, object args) => Navigation.IsPaneOpen = !Navigation.IsPaneOpen;

    public string ProfileLabel(string name) => $"Profile: {name}";

    private void OnSwitchProfile(object sender, RoutedEventArgs e) => App.Session.SwitchProfile();

    private void OnOpenSettings(object sender, RoutedEventArgs e) => navigation?.Show(new SettingsRoute());

    private void OnProfileMenuOpening(object sender, object e) => RequestsMenu.Set(RequestsEntry, App.Session.SignedIn);

    private void OnOpenRequests(object sender, RoutedEventArgs e) => navigation?.Go(new RequestsRoute());

    private void OnSignOut(object sender, RoutedEventArgs e) => _ = App.Session.SignOutAsync();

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
