using Microsoft.UI.Xaml;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class PersonPage : ScreenPage
{
    public PersonPage()
    {
        InitializeComponent();
    }

    public PersonViewModel ViewModel => (PersonViewModel)Screen!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
