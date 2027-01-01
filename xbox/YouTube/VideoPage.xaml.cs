using System.ComponentModel;
using RabbitEars.Core;
using RabbitEars.Core.Together;
using RabbitEars.Core.YouTube;
using RabbitEars.Ui;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>A YouTube video: Play or Resume, the watched toggle, its channel, the videos either side of it and more from its channel.</summary>
public sealed partial class VideoPage : ScreenPage
{
    public VideoPage()
    {
        InitializeComponent();
        Loaded += (_, _) => FirstFocus.Take(PlayButton, ViewModel);
    }

    public VideoViewModel ViewModel => (VideoViewModel)Screen!;

    /// <summary>Watch Together on this video: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
    public TitleTogether Together { get; private set; } = null!;

    protected override void Appear(ScreenViewModel screen)
    {
        Together = new TitleTogether(App.Session.SignedIn!, ViewModel.VideoId);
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

    // In a Watch Together, Play plays for every member.
    private void OnPlay(object sender, RoutedEventArgs e)
    {
        if (Together.InSync) Together.PlayTogetherCommand.Execute(null);
        else ViewModel.PlayCommand.Execute(null);
    }

    private void OnRetry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    // Start over and Dismiss hide while watching together, as Play plays for every member.
    private void OnMore(object sender, RoutedEventArgs e) =>
        _ = AddMenu.ShowMoreAsync(this, (FrameworkElement)sender, new VideoRoute(ViewModel.VideoId), Together.CanOpen,
            Together.InSync ? false : null, Take);

    private bool Take(MenuEntry entry)
    {
        if (entry.Action != MenuAction.WatchTogether) return false;
        Together.OpenCommand.Execute(null);
        return true;
    }
}
