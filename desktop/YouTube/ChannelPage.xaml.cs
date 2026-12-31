using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.YouTube;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class ChannelPage : ScreenPage
{
    public ChannelPage()
    {
        InitializeComponent();
    }

    public ChannelViewModel ViewModel => (ChannelViewModel)Screen!;

    private void FillSort(object sender, object e) => ListLook.FillSort((MenuFlyout)sender, ViewModel.VideoSort);

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
