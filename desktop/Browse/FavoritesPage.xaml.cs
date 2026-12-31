using Microsoft.UI.Xaml;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class FavoritesPage : ScreenPage
{
    public FavoritesPage()
    {
        InitializeComponent();
    }

    public FavoritesViewModel ViewModel => (FavoritesViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
