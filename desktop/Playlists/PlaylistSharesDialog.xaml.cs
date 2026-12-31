using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;

namespace RabbitEars.Desktop;

/// <summary>Whom the owner shares a playlist with; each change applies at once.</summary>
public sealed partial class PlaylistSharesDialog : ContentDialog
{
    public PlaylistSharesDialog(PlaylistSharesViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public PlaylistSharesViewModel ViewModel { get; }

    private void Appear(ContentDialog sender, ContentDialogOpenedEventArgs args) => _ = ViewModel.AppearAsync();

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private async void ChangeAccess(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { Tag: ShareRow row } box) return;
        if (e.AddedItems.FirstOrDefault() is not Choice<PlaylistShareAccess?> choice || choice.Value == row.Access) return;
        await ViewModel.SetAccessAsync(row, choice.Value);
        // A refusal leaves the row as it was: so does the picker.
        if (ViewModel.ChangeError is not null) box.SelectedItem = PlaylistLook.AccessOf(row.Choices, row.Access);
    }
}
