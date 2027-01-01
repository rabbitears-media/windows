using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Api.Models;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Together;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class ItemPage : ScreenPage
{
    public ItemPage()
    {
        InitializeComponent();
    }

    public ItemViewModel ViewModel => (ItemViewModel)Screen!;

    /// <summary>Watch Together on what Play plays: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
    public TitleTogether Together { get; private set; } = null!;

    protected override void Appear(ScreenViewModel screen)
    {
        if (App.Window is { } window) ViewModel.Attach(DeviceSnapshot.For(App.Session.SignedIn!, Display.Facts(window.AppWindow)));
        Together = TitleTogether.For(App.Session.SignedIn!, ViewModel);
        _ = Together.AppearAsync();
        base.Appear(screen);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Together.Disappear();
        Together.Dispose();
    }

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void SeeAll(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Route route) Navigator?.Go(route);
    }

    private void OpenLink(object sender, RoutedEventArgs e) => SeeAll(sender, e);

    private void OpenEpisode(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EpisodeRow row) Navigator?.Go(row.Route);
    }

    private void PlayEpisode(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EpisodeRow row) ViewModel.PlayEpisodeCommand.Execute(row);
    }

    private void OpenNextUp(object sender, RoutedEventArgs e)
    {
        if (ViewModel.NextUp is { } row) Navigator?.Go(row.Route);
    }

    private void OpenNeighbor(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Card card) ViewModel.ReplaceWithCommand.Execute(card);
    }

    private void ChooseFor(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is ForChoice choice && choice.Audience != ViewModel.ForSetting) ViewModel.SetForCommand.Execute(choice);
    }

    private void MoreOpening(object sender, object e) => DownloadMenu.Set(DownloadEntry, Keeps);

    private void Download(object sender, RoutedEventArgs e) => DownloadMenu.Choose(this, Keeps);

    private KeepTarget Keeps => new(KeepScope.Item, ViewModel.ItemId, ViewModel.Title, false, EditionId: ViewModel.HasEditions ? ViewModel.SelectedEdition?.Id : null);

    private async void AddToPlaylist(object sender, RoutedEventArgs e)
    {
        var kind = ViewModel.Kind == DetailKind.Movie ? PlaylistKind.Movies : PlaylistKind.Tv;
        var edition = ViewModel.HasEditions ? ViewModel.SelectedEdition?.Id : null;
        var dialog = new AddToPlaylistDialog(new AddToPlaylistViewModel(App.Session.SignedIn!, kind, ViewModel.ItemId, null, edition))
        {
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
    }

    private async void AddToStation(object sender, RoutedEventArgs e)
    {
        var kind = ViewModel.Kind == DetailKind.Movie ? PlaylistKind.Movies : PlaylistKind.Tv;
        var edition = ViewModel.HasEditions ? ViewModel.SelectedEdition?.Id : null;
        var dialog = new AddToStationDialog(new AddToStationViewModel(App.Session.SignedIn!, kind, ViewModel.ItemId, null, edition))
        {
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
    }
}
