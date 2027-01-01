using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class MusicPage : ScreenPage
{
    public MusicPage()
    {
        InitializeComponent();
        ListLook.Accelerate(this, () => ViewModel.Sort);
    }

    public MusicViewModel ViewModel => (MusicViewModel)Screen!;

    private const int BaseTabs = 3;

    // The tabs after the page's own, in order.
    private static readonly ListsView[] ListTabs = [ListsView.Playlists, ListsView.Stations];

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Lists.ViewModel = ViewModel.Views;
        ViewModel.Views.PropertyChanged += OnViewsChanged;
        ShowTab();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.Views.PropertyChanged -= OnViewsChanged;
        base.OnNavigatedFrom(e);
    }

    private void OnViewsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KindViews.Current)) ShowTab();
    }

    private void ShowTab()
    {
        var index = ViewModel.Views.Current is { } view ? BaseTabs + Array.IndexOf(ListTabs, view) : (int)ViewModel.Tab;
        var item = Tabs.Items[index];
        if (Tabs.SelectedItem != item) Tabs.SelectedItem = item;
    }

    // A view the page refuses (Playlists once none is offered) leaves the tab on the view in place.
    private void ChooseTab(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.Items.IndexOf(sender.SelectedItem) is not (var index and >= 0)) return;
        if (index < BaseTabs)
        {
            ViewModel.Views.Choose(null);
            ViewModel.Tab = (MusicTab)index;
        }
        else ViewModel.Views.Choose(ListTabs[index - BaseTabs]);
        ShowTab();
    }

    private void FillSort(object sender, object e) => ListLook.FillSort((MenuFlyout)sender, ViewModel.Sort);

    private void ChoosePick(object sender, SelectionChangedEventArgs e)
    {
        if (((ComboBox)sender).SelectedItem is ListChoice choice) ViewModel.Filters.Picked = choice;
    }

    private void PlaySong(object sender, ItemClickEventArgs e) => ViewModel.PlaySongCommand.Execute(e.ClickedItem);

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void StarSong(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SongRow row) ViewModel.StarSongCommand.Execute(row);
    }
}
