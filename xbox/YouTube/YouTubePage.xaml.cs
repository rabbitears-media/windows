using RabbitEars.Core.Music;
using RabbitEars.Core.YouTube;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>YouTube: the Videos or Channels tab, each with its sort and filters.</summary>
public sealed partial class YouTubePage : ScreenPage
{
    public YouTubePage()
    {
        InitializeComponent();
        Loaded += (_, _) => TabList.Focus(FocusState.Programmatic);
    }

    public YouTubeViewModel ViewModel => (YouTubeViewModel)Screen!;

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TabList.SelectedIndex >= 0) ViewModel.Tab = (YouTubeTab)TabList.SelectedIndex;
    }

    private void OnSort(object sender, RoutedEventArgs e)
    {
        SortFlyout.Hide();
        ViewModel.Sort.Choose((SortOption)((FrameworkElement)sender).Tag);
    }

    private void OnChoice(object sender, RoutedEventArgs e)
    {
        FilterFlyout.Hide();
        ViewModel.Filters.Picked = (ListChoice)((FrameworkElement)sender).Tag;
    }

    private void OnRetry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
