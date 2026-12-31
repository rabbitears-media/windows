using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>Settings' Credits: the data and services the server uses, each opening its site, and the open-source packages the app ships, each opening its license.</summary>
public sealed partial class CreditsPage : ScreenPage
{
    private bool dialogShown;

    public CreditsPage()
    {
        InitializeComponent();
    }

    public CreditsViewModel ViewModel => (CreditsViewModel)Screen!;

    public string PageTitle => CreditsViewModel.Title;

    public string SourcesCaption => CreditsViewModel.SourcesCaption;

    public string PackagesCaption => CreditsViewModel.PackagesCaption;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    // One dialog at a time: a second ShowAsync on the same window throws.
    private async void OnPackage(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not OpenSourcePackage package || dialogShown) return;
        dialogShown = true;
        try
        {
            await new OpenSourceDialog(package) { XamlRoot = XamlRoot }.ShowAsync();
        }
        finally
        {
            dialogShown = false;
        }
    }
}
