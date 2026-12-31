using RabbitEars.Core.Music;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>An album: Play and Shuffle, its songs by disc and track, and more by its artist.</summary>
public sealed partial class AlbumPage : ScreenPage
{
    public AlbumPage()
    {
        InitializeComponent();
        Loaded += (_, _) => FirstFocus.Take(PlayButton, ViewModel);
    }

    public AlbumViewModel ViewModel => (AlbumViewModel)Screen!;

    private void OnSong(object sender, ItemClickEventArgs e) => ViewModel.PlaySongCommand.Execute(e.ClickedItem);

    private void OnRetry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void OnAddToPlaylist(object sender, RoutedEventArgs e) => AddMenu.AddToPlaylist(this, ViewModel.Adds);

    private void OnAddToStation(object sender, RoutedEventArgs e) => AddMenu.AddToStation(this, ViewModel.Adds);
}
