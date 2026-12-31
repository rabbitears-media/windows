using Microsoft.UI.Xaml;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class CollectionsPage : ScreenPage
{
    public CollectionsPage()
    {
        InitializeComponent();
    }

    public CollectionsViewModel ViewModel => (CollectionsViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
