using RabbitEars.Core.YouTube;
using RabbitEars.Ui;
using Windows.UI.Xaml;

namespace RabbitEars.Xbox;

/// <summary>A YouTube video: Play or Resume, the watched toggle, its channel, the videos either side of it and more from its channel.</summary>
public sealed partial class VideoPage : ScreenPage
{
    public VideoPage()
    {
        InitializeComponent();
        Loaded += (_, _) => FirstFocus.Take(PlayButton, ViewModel);
    }

    public VideoViewModel ViewModel => (VideoViewModel)Screen!;

    private void OnRetry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
