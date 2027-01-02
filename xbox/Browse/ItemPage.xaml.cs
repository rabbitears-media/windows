using System.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Together;
using RabbitEars.Ui;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>A movie, show, season or episode: header and actions, then what the view model has for its kind.</summary>
public sealed partial class ItemPage : ScreenPage
{
    private bool seasonFocused;

    public ItemPage()
    {
        InitializeComponent();
    }

    public ItemViewModel ViewModel => (ItemViewModel)Screen!;

    /// <summary>Watch Together on what Play plays: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
    public TitleTogether Together { get; private set; } = null!;

    protected override void Appear(ScreenViewModel screen)
    {
        ViewModel.Attach(DeviceSnapshot.For(App.Session.SignedIn!, PlaybackPage.Facts()));
        Together = TitleTogether.For(App.Session.SignedIn!, ViewModel);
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

    // Start over and Dismiss hide while watching together, as Play plays for every member.
    private void OnMore(object sender, RoutedEventArgs e) =>
        _ = AddMenu.ShowMoreAsync(this, (FrameworkElement)sender, new ItemRoute(ViewModel.ItemId), Together.CanOpen,
            ViewModel.CanStartOver && !Together.InSync, Take);

    /// <summary>More's rows this page runs itself: in the edition chosen here, and Watch Together on what Play plays.</summary>
    private bool Take(MenuEntry entry)
    {
        switch (entry.Action)
        {
            case MenuAction.StartOver:
                ViewModel.StartOverCommand.Execute(null);
                return true;
            case MenuAction.Dismiss or MenuAction.DismissRun:
                ViewModel.DismissCommand.Execute(null);
                return true;
            case MenuAction.WatchTogether:
                Together.OpenCommand.Execute(null);
                return true;
            case MenuAction.For when entry.Checked is { } choice:
                ViewModel.SetForCommand.Execute(choice);
                return true;
            case MenuAction.AddToPlaylist or MenuAction.AddToStation when App.Session.SignedIn is { } signedIn:
                var kind = ViewModel.Kind == DetailKind.Movie ? PlaylistKind.Movies : PlaylistKind.Tv;
                var edition = ViewModel.SelectedEdition?.Id;
                _ = entry.Action == MenuAction.AddToPlaylist
                    ? new AddToPlaylistDialog(new AddToPlaylistViewModel(signedIn, kind, ViewModel.ItemId, editionId: edition)).ShowAsync()
                    : new AddToStationDialog(new AddToStationViewModel(signedIn, kind, ViewModel.ItemId, editionId: edition)).ShowAsync();
                return true;
            default:
                return false;
        }
    }

    private void OnSeeAll(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is HomeShelf { SeeAll: { } route }) Navigator?.Go(route);
    }

    private void OnLink(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is Route route) Navigator?.Go(route);
    }

    private void OnNeighbor(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is Card card) Navigator?.Go(card.Route);
    }

    private void OnEpisode(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EpisodeRow row) Navigator?.Go(row.Route);
    }

    // A season opens on the episode Play would start, once, not again as the page reads itself anew.
    private void OnEpisodeShown(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (seasonFocused || args.InRecycleQueue || args.Item is not EpisodeRow row || row.Id != ViewModel.NextUp?.Id) return;
        seasonFocused = true;
        var container = args.ItemContainer;
        _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => container.Focus(FocusState.Programmatic));
    }
}
