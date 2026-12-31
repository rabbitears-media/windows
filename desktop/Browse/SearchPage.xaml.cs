using Microsoft.UI.Xaml;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class SearchPage : ScreenPage
{
    public SearchPage()
    {
        InitializeComponent();
    }

    public SearchViewModel ViewModel => (SearchViewModel)Screen!;

    private void OnLoaded(object sender, RoutedEventArgs e) => QueryBox.Focus(FocusState.Programmatic);

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
