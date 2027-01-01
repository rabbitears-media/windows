using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Music;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class ArtistPage : ScreenPage
{
    public ArtistPage()
    {
        InitializeComponent();
    }

    public ArtistViewModel ViewModel => (ArtistViewModel)Screen!;

    private void PlaySong(object sender, ItemClickEventArgs e) => ViewModel.PlaySongCommand.Execute(e.ClickedItem);

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void MoreOpening(object sender, object e) => DownloadMenu.Set(DownloadEntry, KeepTarget.Of(ViewModel.Adds));

    private void Download(object sender, RoutedEventArgs e) => DownloadMenu.Choose(this, KeepTarget.Of(ViewModel.Adds));

    private void StarSong(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SongRow row) ViewModel.StarSongCommand.Execute(row);
    }

    private void AddToPlaylist(object sender, RoutedEventArgs e) => AddMenu.AddToPlaylist(this, ViewModel.Adds);

    private void AddToStation(object sender, RoutedEventArgs e) => AddMenu.AddToStation(this, ViewModel.Adds);
}
