using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core.Music;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class MusicPage : ScreenPage
{
    private readonly List<SelectionSync> picks = [];

    public MusicPage()
    {
        InitializeComponent();
        ListLook.Accelerate(this, () => ViewModel.Sort);
    }

    public MusicViewModel ViewModel => (MusicViewModel)Screen!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Tabs.SelectedItem = Tabs.Items[(int)ViewModel.Tab];
        foreach (var list in new ListViewBase[] { AlbumGrid, ArtistGrid, SongList }) picks.Add(new SelectionSync(list, ViewModel.Selection));
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        foreach (var sync in picks) sync.Dispose();
        base.OnNavigatedFrom(e);
    }

    private void ChooseTab(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.Items.IndexOf(sender.SelectedItem) is var index and >= 0) ViewModel.Tab = (MusicTab)index;
    }

    private void FillSort(object sender, object e) => ListLook.FillSort((MenuFlyout)sender, ViewModel.Sort);

    private void ChoosePick(object sender, SelectionChangedEventArgs e)
    {
        if (((ComboBox)sender).SelectedItem is ListChoice choice) ViewModel.Filters.Picked = choice;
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
