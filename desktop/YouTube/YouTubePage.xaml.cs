using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core.Music;
using RabbitEars.Core.YouTube;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class YouTubePage : ScreenPage
{
    public YouTubePage()
    {
        InitializeComponent();
        ListLook.Accelerate(this, () => ViewModel.Sort);
    }

    public YouTubeViewModel ViewModel => (YouTubeViewModel)Screen!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Tabs.SelectedItem = Tabs.Items[(int)ViewModel.Tab];
    }

    private void ChooseTab(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.Items.IndexOf(sender.SelectedItem) is var index and >= 0) ViewModel.Tab = (YouTubeTab)index;
    }

    private void FillSort(object sender, object e) => ListLook.FillSort((MenuFlyout)sender, ViewModel.Sort);

    private void ChoosePick(object sender, SelectionChangedEventArgs e)
    {
        if (((ComboBox)sender).SelectedItem is ListChoice choice) ViewModel.Filters.Picked = choice;
    }

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
