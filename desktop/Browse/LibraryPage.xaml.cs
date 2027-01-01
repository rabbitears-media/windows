using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class LibraryPage : ScreenPage
{
    public LibraryPage()
    {
        InitializeComponent();
        // Ctrl+Alt+1 to 4 choose the sorts in the menu's order, as choosing one there does.
        for (var n = 0; n < 4; n++)
        {
            var index = n;
            var accelerator = new KeyboardAccelerator
            {
                Key = global::Windows.System.VirtualKey.Number1 + index,
                Modifiers = global::Windows.System.VirtualKeyModifiers.Control | global::Windows.System.VirtualKeyModifiers.Menu,
            };
            accelerator.Invoked += (sender, args) =>
            {
                args.Handled = true;
                if (index < ViewModel.Sorts.Count) ViewModel.ChooseSortCommand.Execute(ViewModel.Sorts[index].Sort);
            };
            KeyboardAccelerators.Add(accelerator);
        }
    }

    public LibraryViewModel ViewModel => (LibraryViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void ChooseSort(object sender, ItemClickEventArgs e)
    {
        SortFlyout.Hide();
        if (e.ClickedItem is SortChoice choice) ViewModel.ChooseSortCommand.Execute(choice.Sort);
    }

    private void ToggleReversed(object sender, RoutedEventArgs e) =>
        ViewModel.SetReversedCommand.Execute(((CheckBox)sender).IsChecked == true);

    private void ChooseGenre(object sender, SelectionChangedEventArgs e) =>
        ViewModel.GenreId = (e.AddedItems.FirstOrDefault() as GenreChoice)?.Id;

    private void ChooseAudience(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is AudienceChoice choice) ViewModel.For = choice.Audience;
    }
}
