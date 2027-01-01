using RabbitEars.Core.Browse;
using RabbitEars.Ui;
using Windows.UI.Xaml;

namespace RabbitEars.Xbox;

/// <summary>Home: the hero with Resume and Details, then a shelf of cards per row.</summary>
public sealed partial class HomePage : ScreenPage
{
    public HomePage()
    {
        InitializeComponent();
    }

    public HomeViewModel ViewModel => (HomeViewModel)Screen!;

    private void OnSeeAll(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is HomeShelf { SeeAll: { } route }) Navigator?.Go(route);
    }
}
