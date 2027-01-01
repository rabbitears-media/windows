using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Core.YouTube;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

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

    // The tabs after the page's own, in order.
    private static readonly ListsView[] ListTabs = new ListsView[] { ListsView.Playlists, ListsView.Stations };

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Lists.ViewModel = ViewModel.Views;
    }

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = TabList.SelectedIndex;
        if (index < 0) return;
        if (index < KindLook.YouTubeTabs)
        {
            ViewModel.Views.Choose(null);
            ViewModel.Tab = (YouTubeTab)index;
        }
        else ViewModel.Views.Choose(ListTabs[index - KindLook.YouTubeTabs]);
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
