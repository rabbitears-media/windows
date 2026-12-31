using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class LibraryPage : ScreenPage
{
    public LibraryPage()
    {
        InitializeComponent();
    }

    public LibraryViewModel ViewModel => (LibraryViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void ChooseSort(object sender, ItemClickEventArgs e)
    {
        SortFlyout.Hide();
        if (e.ClickedItem is SortChoice choice) ViewModel.ChooseSortCommand.Execute(choice.Sort);
    }

    private void ChooseGenre(object sender, SelectionChangedEventArgs e) =>
        ViewModel.GenreId = (e.AddedItems.FirstOrDefault() as GenreChoice)?.Id;

    private void ChooseAudience(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is AudienceChoice choice) ViewModel.For = choice.Audience;
    }
}
