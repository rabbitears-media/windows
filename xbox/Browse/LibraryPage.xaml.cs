using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;
using Windows.UI.Xaml;

namespace RabbitEars.Xbox;

/// <summary>Movies or TV: a grid of titles to sort and filter, with the views of collections, playlists and stations.</summary>
public sealed partial class LibraryPage : ScreenPage
{
    public LibraryPage()
    {
        InitializeComponent();
    }

    public LibraryViewModel ViewModel => (LibraryViewModel)Screen!;

    private void OnCollections(object sender, RoutedEventArgs e) => Navigator?.Go(new CollectionsRoute());

    private void OnPlaylists(object sender, RoutedEventArgs e) => Navigator?.Go(new PlaylistsRoute());

    private void OnStations(object sender, RoutedEventArgs e) => Navigator?.Go(new StationsRoute());

    private void OnSort(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is SortChoice choice) ViewModel.ChooseSortCommand.Execute(choice.Sort);
    }

    private void OnAnyGenre(object sender, RoutedEventArgs e) => ViewModel.GenreId = null;

    private void OnGenre(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is GenreChoice choice) ViewModel.GenreId = choice.Id;
    }

    private void OnAudience(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is AudienceChoice choice) ViewModel.For = choice.Audience;
    }
}
