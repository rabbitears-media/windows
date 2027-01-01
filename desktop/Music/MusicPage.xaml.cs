using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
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

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Tabs.SelectedItem = Tabs.Items[(int)ViewModel.Tab];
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

    private void PlaySong(object sender, ItemClickEventArgs e) => ViewModel.PlaySongCommand.Execute(e.ClickedItem);

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void StarSong(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SongRow row) ViewModel.StarSongCommand.Execute(row);
    }
}
