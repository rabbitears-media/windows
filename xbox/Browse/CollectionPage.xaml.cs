using System.ComponentModel;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Together;
using RabbitEars.Ui;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>A movie collection: its place and actions, then its movies.</summary>
public sealed partial class CollectionPage : ScreenPage
{
    public CollectionPage()
    {
        InitializeComponent();
    }

    public CollectionViewModel ViewModel => (CollectionViewModel)Screen!;

    /// <summary>Watch Together on the movie Play plays: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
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
        _ = AddMenu.ShowMoreAsync(this, (FrameworkElement)sender, new CollectionRoute(ViewModel.CollectionId), Together.CanOpen, take: Take);

    /// <summary>More's rows this page runs itself: its place's, which it shows, and Watch Together on what Play plays.</summary>
    private bool Take(MenuEntry entry)
    {
        System.Windows.Input.ICommand? command = entry.Action switch
        {
            MenuAction.StartOverProgress => ViewModel.StartOverProgressCommand,
            MenuAction.SkipToNext => ViewModel.SkipToNextCommand,
            MenuAction.ClearProgress or MenuAction.DismissRun => ViewModel.ClearProgressCommand,
            MenuAction.WatchTogether => Together.OpenCommand,
            _ => null,
        };
        command?.Execute(null);
        return command is not null;
    }
}
