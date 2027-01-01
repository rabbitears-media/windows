using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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

    private void HeroMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        if (ViewModel.Hero is { } hero) AddMenu.Open(this, (FrameworkElement)sender, hero, e);
    }

    private void PlayedCardMenu(UIElement sender, ContextRequestedEventArgs e) => DetailsMenu((ListViewBase)sender, e);

    private void ShelfCardMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        if (BrowseLook.PlaysOnClick((sender as FrameworkElement)?.Tag as string)) DetailsMenu((ListViewBase)sender, e);
    }

    // A click on these cards plays them, so their menu leads with Go to details.
    private void DetailsMenu(ListViewBase list, ContextRequestedEventArgs e)
    {
        if (ItemUnder.Of(list, e.OriginalSource) is Card card && list.ContainerFromItem(card) is FrameworkElement container)
            AddMenu.Open(this, container, card, e, card.Route);
    }
}
