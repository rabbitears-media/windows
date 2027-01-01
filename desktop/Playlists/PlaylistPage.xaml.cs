using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Together;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class PlaylistPage : ScreenPage
{
    public PlaylistPage()
    {
        InitializeComponent();
    }

    public PlaylistViewModel ViewModel => (PlaylistViewModel)Screen!;

    /// <summary>Watch Together on the row Play plays: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
    public TitleTogether Together { get; private set; } = null!;

    protected override void Appear(ScreenViewModel screen)
    {
        Together = TitleTogether.For(App.Session.SignedIn!, ViewModel, () => ViewModel.PlayItemId);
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

    private void OpenEntry(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EntryRow row) ViewModel.OpenCommand.Execute(row);
    }

    private void PlayFromHere(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EntryRow row) ViewModel.PlayEntryCommand.Execute(row);
    }

    private void OpenEntryMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EntryRow row) ViewModel.OpenCommand.Execute(row);
    }

    private void RemoveEntry(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EntryRow row) ViewModel.RemoveEntryCommand.Execute(row);
    }

    private void StarSong(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EntryRow row) ViewModel.StarSongCommand.Execute(row);
    }

    private void AddToPlaylist(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EntryRow { Add: { } target }) AddMenu.AddToPlaylist(this, target);
    }

    private void AddToStation(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EntryRow { Add: { } target }) AddMenu.AddToStation(this, target);
    }

    private void MoreOpening(object sender, object e) => DownloadMenu.Set(DownloadEntry, KeepTarget.Of(ViewModel.Adds));

    private void Download(object sender, RoutedEventArgs e) => DownloadMenu.Choose(this, KeepTarget.Of(ViewModel.Adds));

    private void AddItToPlaylist(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Adds is { } adds) AddMenu.AddToPlaylist(this, adds);
    }

    private void AddItToStation(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Adds is { } adds) AddMenu.AddToStation(this, adds);
    }

    // The menu's items past the adds (its separator and Remove) are for those who may edit the entries.
    private void EntryMenuOpening(object sender, object e)
    {
        if (sender is not MenuFlyout menu) return;
        foreach (var item in menu.Items.Skip(4)) item.Visibility = Show.If(ViewModel.CanEditEntries);
    }

    // The list has moved the dragged row within Entries itself: its place there is the entry's new place.
    private void EntriesMoved(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (args.Items.Count > 0 && args.Items[0] is EntryRow row) _ = ViewModel.MoveEntryAsync(row, ViewModel.Entries.IndexOf(row));
    }

    private async void Rename(object sender, RoutedEventArgs e) => await PlaylistDialogs.RenameAsync(XamlRoot, ViewModel);

    private async void SetImage(object sender, RoutedEventArgs e) => await PlaylistDialogs.SetImageAsync(XamlRoot, ViewModel);

    private async void ShowShares(object sender, RoutedEventArgs e) => await PlaylistDialogs.ShowSharesAsync(XamlRoot, ViewModel);

    private async void EditRules(object sender, RoutedEventArgs e) => await PlaylistDialogs.EditRulesAsync(XamlRoot, ViewModel);

    private async void Delete(object sender, RoutedEventArgs e) => await PlaylistDialogs.DeleteAsync(XamlRoot, ViewModel);
}
