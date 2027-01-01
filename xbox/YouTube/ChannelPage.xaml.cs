using System.ComponentModel;
using RabbitEars.Core;
using RabbitEars.Core.Music;
using RabbitEars.Core.Together;
using RabbitEars.Core.YouTube;
using RabbitEars.Ui;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>A channel: Play or Resume, Shuffle, the watched toggle, and its videos in the order picked.</summary>
public sealed partial class ChannelPage : ScreenPage
{
    public ChannelPage()
    {
        InitializeComponent();
        Loaded += (_, _) => FirstFocus.Take(PlayButton, ViewModel);
    }

    public ChannelViewModel ViewModel => (ChannelViewModel)Screen!;

    /// <summary>Watch Together on the video Play plays: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
    public TitleTogether Together { get; private set; } = null!;

    protected override void Appear(ScreenViewModel screen)
    {
        Together = TitleTogether.For(App.Session.SignedIn!, ViewModel, () => ViewModel.PlayItemId);
        Together.PropertyChanged += OnTogether;
        _ = Together.AppearAsync();
        base.Appear(screen);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Together.PropertyChanged -= OnTogether;
        Together.Disappear();
        Together.Dispose();
    }

    // The lobby takes the actions' place with the focus, and gives both back.
    private void OnTogether(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TitleTogether.InLobby)) return;
        Control target = Together.InLobby ? LobbyPlay : PlayButton;
        _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => target.Focus(FocusState.Programmatic));
    }

    private void OnMore(object sender, RoutedEventArgs e) =>
        _ = AddMenu.ShowMoreAsync(this, (FrameworkElement)sender, new ChannelRoute(ViewModel.ChannelId), Together.CanOpen, take: Take);

    private bool Take(MenuEntry entry)
    {
        if (entry.Action != MenuAction.WatchTogether) return false;
        Together.OpenCommand.Execute(null);
        return true;
    }

    private void OnSort(object sender, RoutedEventArgs e)
    {
        SortFlyout.Hide();
        ViewModel.VideoSort.Choose((SortOption)((FrameworkElement)sender).Tag);
    }

    private void OnRetry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
