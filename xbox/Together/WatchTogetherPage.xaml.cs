using RabbitEars.Core.Together;
using RabbitEars.Ui;
using Windows.UI.Xaml;

namespace RabbitEars.Xbox;

/// <summary>The open Watch Togethers: the one this device is in, then a row per one to open or join.</summary>
public sealed partial class WatchTogetherPage : ScreenPage
{
    public WatchTogetherPage()
    {
        InitializeComponent();
    }

    public WatchTogetherViewModel ViewModel => (WatchTogetherViewModel)Screen!;

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is TogetherRow row) ViewModel.OpenCommand.Execute(row);
    }

    private void OnJoin(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is TogetherRow row) ViewModel.JoinCommand.Execute(row);
    }
}
