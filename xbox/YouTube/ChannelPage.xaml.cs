using RabbitEars.Core.Music;
using RabbitEars.Core.YouTube;
using RabbitEars.Ui;
using Windows.UI.Xaml;

namespace RabbitEars.Xbox;

/// <summary>A channel: Play or Resume, Shuffle, the watched toggle, and its videos in the order picked.</summary>
public sealed partial class ChannelPage : ScreenPage
{
    public ChannelPage()
    {
        InitializeComponent();
        Loaded += (_, _) => FirstFocus.Take(PlayButton, ViewModel);
    }

    public ChannelViewModel ViewModel => (ChannelViewModel)Screen!;

    private void OnSort(object sender, RoutedEventArgs e)
    {
        SortFlyout.Hide();
        ViewModel.VideoSort.Choose((SortOption)((FrameworkElement)sender).Tag);
    }

    private void OnRetry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
