using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;

namespace RabbitEars.Xbox;

/// <summary>Home: the hero with Resume and Details, then a shelf of cards per row.</summary>
public sealed partial class HomePage : ScreenPage
{
    private Card? menuCard;

    public HomePage()
    {
        InitializeComponent();
    }

    public HomeViewModel ViewModel => (HomeViewModel)Screen!;

    private void OnSeeAll(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is HomeShelf { SeeAll: { } route }) Navigator?.Go(route);
    }

    private void OnCardMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        var list = (ListViewBase)sender;
        if (ItemUnder.Of(list, e.OriginalSource) is not Card card || list.ContainerFromItem(card) is not FrameworkElement container) return;
        menuCard = card;
        ((MenuFlyout)Resources["CardMenu"]).ShowAt(container);
        e.Handled = true;
    }

    private void OnMenuPlay(object sender, RoutedEventArgs e) => ViewModel.PlayCommand.Execute(menuCard);

    private void OnMenuDismiss(object sender, RoutedEventArgs e) => ViewModel.DismissCommand.Execute(menuCard);
}
