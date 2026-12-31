using RabbitEars.Core.Music;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>An artist: Play and Shuffle, the Popular songs, and the albums newest first.</summary>
public sealed partial class ArtistPage : ScreenPage
{
    public ArtistPage()
    {
        InitializeComponent();
        Loaded += (_, _) => FirstFocus.Take(PlayButton, ViewModel);
    }

    public ArtistViewModel ViewModel => (ArtistViewModel)Screen!;

    private void OnSong(object sender, ItemClickEventArgs e) => ViewModel.PlaySongCommand.Execute(e.ClickedItem);

    private void OnRetry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void OnAddToPlaylist(object sender, RoutedEventArgs e) => AddMenu.AddToPlaylist(this, ViewModel.Adds);

    private void OnAddToStation(object sender, RoutedEventArgs e) => AddMenu.AddToStation(this, ViewModel.Adds);
}
