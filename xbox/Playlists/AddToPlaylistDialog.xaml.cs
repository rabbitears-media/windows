using System.ComponentModel;
using RabbitEars.Core.Playlists;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>Add to playlist: choose, or make, a playlist to put a title in; it closes once the title is in.</summary>
public sealed partial class AddToPlaylistDialog : ContentDialog
{
    public AddToPlaylistDialog(AddToPlaylistViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Opened += OnOpened;
        Closed += OnClosed;
    }

    public AddToPlaylistViewModel ViewModel { get; }

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        ViewModel.PropertyChanged += OnChanged;
        _ = ViewModel.AppearAsync();
    }

    private void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        ViewModel.PropertyChanged -= OnChanged;
        ViewModel.Dispose();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AddToPlaylistViewModel.IsDone) && ViewModel.IsDone) Hide();
    }

    private void OnPlaylist(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PlaylistChoice choice) ViewModel.AddCommand.Execute(choice);
    }

    private void OnEdition(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EditionChoice choice) ViewModel.ChooseEditionCommand.Execute(choice);
    }
}
