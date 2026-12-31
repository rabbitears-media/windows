using Microsoft.UI.Xaml;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;
using Windows.ApplicationModel.DataTransfer;

namespace RabbitEars.Desktop;

/// <summary>Settings' Troubleshooting: this device's details and recent errors, to copy or send to the server's log.</summary>
public sealed partial class TroubleshootingPage : ScreenPage
{
    public TroubleshootingPage()
    {
        InitializeComponent();
    }

    public TroubleshootingViewModel ViewModel => (TroubleshootingViewModel)Screen!;

    public string PageTitle => TroubleshootingViewModel.Title;

    public string ErrorsCaption => TroubleshootingViewModel.ErrorsCaption;

    public string CopyText => TroubleshootingViewModel.CopyText;

    public string SendText => TroubleshootingViewModel.SendText;

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(ViewModel.Text);
        Clipboard.SetContent(package);
        ViewModel.DidCopy();
    }
}
