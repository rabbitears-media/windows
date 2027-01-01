using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core;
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

    private void PlayEntry(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EntryRow row) ViewModel.PlayEntryCommand.Execute(row);
    }

    private void StarSong(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EntryRow row) ViewModel.StarSongCommand.Execute(row);
    }

    private void OpenMore(object sender, RoutedEventArgs e) => PlaylistMenu.ShowMore(this, (FrameworkElement)sender, ViewModel, Together);

    // A click plays from the entry, so the menu is its tile's, played from the entry, with Remove for those who may edit.
    private void RowMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is not EntryRow row) return;
        e.Handled = true;
        var at = (FrameworkElement)sender;
        var pointed = e.TryGetPosition(at, out var point);
        _ = AddMenu.OpenEntryAsync(this, at, row, pointed ? point : null, () => ViewModel.PlayEntryCommand.Execute(row),
            ViewModel.CanEditEntries ? () => ViewModel.RemoveEntryCommand.Execute(row) : null);
    }

    // The list has moved the dragged row within Entries itself: its place there is the entry's new place.
    private void EntriesMoved(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (args.Items.Count > 0 && args.Items[0] is EntryRow row) _ = ViewModel.MoveEntryAsync(row, ViewModel.Entries.IndexOf(row));
    }
}
