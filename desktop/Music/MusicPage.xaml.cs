using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class MusicPage : ScreenPage, ISelectsTiles
{
    private readonly List<SelectionSync> picks = [];

    public MusicPage()
    {
        InitializeComponent();
        ListLook.Accelerate(this, () => ViewModel.Sort);
    }

    public MusicViewModel ViewModel => (MusicViewModel)Screen!;

    LibrarySelection ISelectsTiles.Selection => ViewModel.Selection;

    IEnumerable<ListViewBase> ISelectsTiles.Lists => [AlbumGrid, ArtistGrid, SongList];

    private const int BaseTabs = 3;

    // The tabs after the page's own, in order.
    private static readonly ListsView[] ListTabs = [ListsView.Playlists, ListsView.Stations];

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Lists.ViewModel = ViewModel.Views;
        ViewModel.Views.PropertyChanged += OnViewsChanged;
        ShowTab();
        foreach (var list in new ListViewBase[] { AlbumGrid, ArtistGrid, SongList }) picks.Add(new SelectionSync(list, ViewModel.Selection));
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        foreach (var sync in picks) sync.Dispose();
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

    private void FillGenres(object sender, object e)
    {
        var menu = (MenuFlyout)sender;
        menu.Items.Clear();
        foreach (var choice in ViewModel.Filters.Choices)
        {
            var item = new RadioMenuFlyoutItem { Text = choice.Name, IsChecked = choice == ViewModel.Filters.Picked, GroupName = "pick" };
            item.Click += (_, _) => ViewModel.Filters.Picked = choice;
            menu.Items.Add(item);
        }
    }

    private void BeginSelecting(object sender, RoutedEventArgs e) => ViewModel.Selection.Begin();

    /// <summary>A click opens a card, except while selecting, when the list toggles it, and with Ctrl or Shift down, which starts selecting with it.</summary>
    private void OpenOrPick(object sender, ItemClickEventArgs e)
    {
        if (!Picking((ListViewBase)sender, e)) OpenCard(sender, e);
    }

    private void PlayOrPickSong(object sender, ItemClickEventArgs e)
    {
        if (!Picking((ListViewBase)sender, e)) ViewModel.PlaySongCommand.Execute(e.ClickedItem);
    }

    private bool Picking(ListViewBase list, ItemClickEventArgs e) =>
        ViewModel.Selection.Active || (e.ClickedItem is { } row && SelectionSync.Begin(list, ViewModel.Selection, row));

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void StarSong(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SongRow row) ViewModel.StarSongCommand.Execute(row);
    }
}
