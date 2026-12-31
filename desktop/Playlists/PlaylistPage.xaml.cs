using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class PlaylistPage : ScreenPage
{
    public PlaylistPage()
    {
        InitializeComponent();
    }

    public PlaylistViewModel ViewModel => (PlaylistViewModel)Screen!;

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

    private void AddToPlaylist(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EntryRow { Add: { } target }) AddMenu.AddToPlaylist(this, target);
    }

    private void AddToStation(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EntryRow { Add: { } target }) AddMenu.AddToStation(this, target);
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

    private async void Rename(object sender, RoutedEventArgs e)
    {
        var dialog = new NameDialog("Rename playlist", "Save", ViewModel.Name, false, RenameAsync) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();
    }

    private async Task<string?> RenameAsync(PlaylistKind kind, string name) =>
        (await ViewModel.RenameAsync(name)) ? null : ViewModel.ActionError ?? "Enter a name.";

    private async void SetImage(object sender, RoutedEventArgs e)
    {
        if (ViewModel.CreateImageEditor() is not { } image) return;
        await new PlaylistImageDialog(image) { XamlRoot = XamlRoot }.ShowAsync();
        image.Dispose();
    }

    private async void ShowShares(object sender, RoutedEventArgs e)
    {
        if (ViewModel.CreateShares() is not { } shares) return;
        await new PlaylistSharesDialog(shares) { XamlRoot = XamlRoot }.ShowAsync();
        shares.Dispose();
    }

    private async void EditRules(object sender, RoutedEventArgs e)
    {
        if (ViewModel.CreateRulesEditor() is { } rules) await new SmartRulesDialog(rules) { XamlRoot = XamlRoot }.ShowAsync();
    }

    private async void Delete(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = ViewModel.DeleteQuestion,
            Content = PlaylistViewModel.DeleteMessage,
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) ViewModel.DeleteCommand.Execute(null);
    }
}
