using Microsoft.UI.Xaml;
using RabbitEars.Core.YouTube;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class VideoPage : ScreenPage
{
    public VideoPage()
    {
        InitializeComponent();
    }

    public VideoViewModel ViewModel => (VideoViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
