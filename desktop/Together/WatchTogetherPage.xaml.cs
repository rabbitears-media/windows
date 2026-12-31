using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Together;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class WatchTogetherPage : ScreenPage
{
    public WatchTogetherPage()
    {
        InitializeComponent();
    }

    public WatchTogetherViewModel ViewModel => (WatchTogetherViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void OpenRow(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TogetherRow row) ViewModel.OpenCommand.Execute(row);
    }

    private void JoinRow(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is TogetherRow row) ViewModel.JoinCommand.Execute(row);
    }
}
