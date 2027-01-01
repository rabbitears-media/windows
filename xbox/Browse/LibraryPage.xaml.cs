using RabbitEars.Core.Browse;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>Movies or TV: a grid of titles to sort and filter, and in its place the views of collections, playlists and stations.</summary>
public sealed partial class LibraryPage : ScreenPage
{
    public LibraryPage()
    {
        InitializeComponent();
    }

    public LibraryViewModel ViewModel => (LibraryViewModel)Screen!;

    // The view each tab shows, in tab order; null is the page's own titles.
    private static readonly ListsView?[] TabViews = new ListsView?[] { null, ListsView.Collections, ListsView.Playlists, ListsView.Stations };

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Lists.ViewModel = ViewModel.Views;
    }

    private void OnViewChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewList.SelectedIndex >= 0) ViewModel.Views.Choose(TabViews[ViewList.SelectedIndex]);
    }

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
