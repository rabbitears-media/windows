using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core;
using RabbitEars.Core.Together;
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

    /// <summary>Watch Together on the video Play plays: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
    public TitleTogether Together { get; private set; } = null!;

    protected override void Appear(ScreenViewModel screen)
    {
        Together = TitleTogether.For(App.Session.SignedIn!, ViewModel, () => ViewModel.PlayItemId);
        _ = Together.AppearAsync();
        base.Appear(screen);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Together.Disappear();
        Together.Dispose();
    }

    private void OpenMore(object sender, RoutedEventArgs e) =>
        _ = AddMenu.ShowMoreAsync(this, (FrameworkElement)sender, new ChannelRoute(ViewModel.ChannelId), Together.CanOpen, take: TakeTogether);

    private bool TakeTogether(MenuEntry entry)
    {
        if (entry.Action != MenuAction.WatchTogether) return false;
        Together.OpenCommand.Execute(null);
        return true;
    }

    // Each order with the current one marked; choosing it again changes nothing.
    private void FillSort(object sender, object e)
    {
        var menu = (MenuFlyout)sender;
        menu.Items.Clear();
        foreach (var option in ViewModel.VideoSort.Options)
        {
            var item = new RadioMenuFlyoutItem { Text = option.Title, IsChecked = option == ViewModel.VideoSort.Chosen, GroupName = "sort" };
            item.Click += (_, _) =>
            {
                if (option != ViewModel.VideoSort.Chosen) ViewModel.VideoSort.Choose(option);
            };
            menu.Items.Add(item);
        }
    }

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
