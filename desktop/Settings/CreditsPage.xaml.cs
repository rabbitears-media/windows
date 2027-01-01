using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>Settings' Credits: the data and services the server uses, each opening its site, and the open-source packages the app ships, each opening its license in place of the list.</summary>
public sealed partial class CreditsPage : ScreenPage
{
    public CreditsPage()
    {
        InitializeComponent();
    }

    public CreditsViewModel ViewModel => (CreditsViewModel)Screen!;

    public string PageTitle => CreditsViewModel.Title;

    public string SourcesCaption => CreditsViewModel.SourcesCaption.ToUpperInvariant();

    public string PackagesCaption => CreditsViewModel.PackagesCaption.ToUpperInvariant();

    public Visibility Unopened(OpenSourcePackage? opened) => Show.If(opened is null);

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void OnPackage(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is OpenSourcePackage package) ViewModel.OpenCommand.Execute(package);
    }
}
