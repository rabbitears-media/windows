using RabbitEars.Core.Music;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>Music: Recently played over the Albums, Artists or Songs tab, each with its sort and filters.</summary>
public sealed partial class MusicPage : ScreenPage
{
    public MusicPage()
    {
        InitializeComponent();
        Loaded += (_, _) => TabList.Focus(FocusState.Programmatic);
    }

    public MusicViewModel ViewModel => (MusicViewModel)Screen!;

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TabList.SelectedIndex >= 0) ViewModel.Tab = (MusicTab)TabList.SelectedIndex;
    }

    private void OnSort(object sender, RoutedEventArgs e)
    {
        SortFlyout.Hide();
        ViewModel.Sort?.Choose((SortOption)((FrameworkElement)sender).Tag);
    }

    private void OnChoice(object sender, RoutedEventArgs e)
    {
        FilterFlyout.Hide();
        ViewModel.Filters.Picked = (ListChoice)((FrameworkElement)sender).Tag;
    }

    private void OnSong(object sender, ItemClickEventArgs e) => ViewModel.PlaySongCommand.Execute(e.ClickedItem);

    private void OnRetry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
