using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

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
        if (index < KindLook.MusicTabs)
        {
            ViewModel.Views.Choose(null);
            ViewModel.Tab = (MusicTab)index;
        }
        else ViewModel.Views.Choose(ListTabs[index - KindLook.MusicTabs]);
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
