using Microsoft.UI.Xaml;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class OccasionPage : ScreenPage
{
    public OccasionPage()
    {
        InitializeComponent();
    }

    public OccasionViewModel ViewModel => (OccasionViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
