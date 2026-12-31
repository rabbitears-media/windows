using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class HomePage : ScreenPage
{
    public HomePage()
    {
        InitializeComponent();
    }

    public HomeViewModel ViewModel => (HomeViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void PlayCard(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Card card) ViewModel.PlayCommand.Execute(card);
    }

    private void OpenShelfCard(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not Card card) return;
        if (BrowseLook.PlaysOnClick((sender as FrameworkElement)?.Tag as string)) ViewModel.PlayCommand.Execute(card);
        else Navigator?.Go(card.Route);
    }

    private void SeeAll(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Route route) Navigator?.Go(route);
    }

    private void OpenDetails(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Card card) Navigator?.Go(card.Route);
    }

    private void Dismiss(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Card card) ViewModel.DismissCommand.Execute(card);
    }

    private void AddToPlaylist(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Card { Add: { } target }) AddMenu.AddToPlaylist(this, target);
    }

    private void AddToStation(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Card { Add: { } target }) AddMenu.AddToStation(this, target);
    }
}
