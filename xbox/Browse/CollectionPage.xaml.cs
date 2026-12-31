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

    /// <summary>A kid has no playlists to add to.</summary>
    public bool CanAddToPlaylist => App.Session.SignedIn?.Profile.Kind == AccountKind.Adult;

    private async void OnAddToPlaylist(object sender, RoutedEventArgs e)
    {
        if (App.Session.SignedIn is not { } signedIn) return;
        var add = new AddToPlaylistViewModel(signedIn, PlaylistKind.Movies, collectionId: ViewModel.CollectionId);
        await new AddToPlaylistDialog(add).ShowAsync();
    }

    private async void OnAddToStation(object sender, RoutedEventArgs e)
    {
        if (App.Session.SignedIn is not { } signedIn) return;
        var add = new AddToStationViewModel(signedIn, PlaylistKind.Movies, collectionId: ViewModel.CollectionId);
        await new AddToStationDialog(add).ShowAsync();
    }
}
