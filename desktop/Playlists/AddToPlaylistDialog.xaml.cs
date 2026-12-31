using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Playlists;

namespace RabbitEars.Desktop;

/// <summary>Add to playlist: the dialog over <see cref="AddToPlaylistViewModel"/>; the caller sets XamlRoot and shows it.</summary>
public sealed partial class AddToPlaylistDialog : ContentDialog
{
    public AddToPlaylistDialog(AddToPlaylistViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Opened += (_, _) => _ = ViewModel.AppearAsync();
        Closed += (_, _) => ViewModel.Dispose();
    }

    public AddToPlaylistViewModel ViewModel { get; }

    private void ChoosePlaylist(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PlaylistChoice choice) ViewModel.AddCommand.Execute(choice);
    }

    private void ChooseEdition(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EditionChoice choice) ViewModel.ChooseEditionCommand.Execute(choice);
    }
}
