using Microsoft.UI.Xaml;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>Settings' Credits: the data and services the server uses, each opening its site.</summary>
public sealed partial class CreditsPage : ScreenPage
{
    public CreditsPage()
    {
        InitializeComponent();
    }

    public CreditsViewModel ViewModel => (CreditsViewModel)Screen!;

    public string PageTitle => CreditsViewModel.Title;

    public string SourcesCaption => CreditsViewModel.SourcesCaption;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
