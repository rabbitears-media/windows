using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core;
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

    private void StarSong(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SongRow row) ViewModel.StarSongCommand.Execute(row);
    }

    private void OpenMore(object sender, RoutedEventArgs e) =>
        _ = AddMenu.ShowMoreAsync(this, (FrameworkElement)sender, new ArtistRoute(ViewModel.ArtistId));
}
