using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;
using RabbitEars.Windows.Media;
using Windows.ApplicationModel.DataTransfer;

namespace RabbitEars.Desktop;

/// <summary>Settings' Troubleshooting: this device's details and recent errors, to copy or send to the server's log, and Reset.</summary>
public sealed partial class TroubleshootingPage : ScreenPage
{
    private bool asking;

    public TroubleshootingPage()
    {
        InitializeComponent();
    }

    public TroubleshootingViewModel ViewModel => (TroubleshootingViewModel)Screen!;

    public string PageTitle => TroubleshootingViewModel.Title;

    public string ErrorsCaption => TroubleshootingViewModel.ErrorsCaption;

    public string CopyText => TroubleshootingViewModel.CopyText;

    public string SendText => TroubleshootingViewModel.SendText;

    public string ResetTitle => TroubleshootingViewModel.ResetTitle;

    public string ResetCallout => TroubleshootingViewModel.ResetCallout;

    public string ResetDetail => TroubleshootingViewModel.ResetDetail;

    public string ResetButton => TroubleshootingViewModel.ResetButton;

    // The screen and decoders a play request would declare now, for the capability rows and the report.
    protected override void Appear(ScreenViewModel screen)
    {
        if (App.Window is { } window) ViewModel.Attach(Display.Facts(window.AppWindow), MediaPlayerAdapter.ProbeAsync);
        base.Appear(screen);
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(ViewModel.Text);
        Clipboard.SetContent(package);
        ViewModel.DidCopy();
    }

    private async void OnReset(object sender, RoutedEventArgs e)
    {
        // One dialog at a time: a second ShowAsync on the same window throws.
        if (asking) return;
        asking = true;
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = ViewModel.ResetQuestion,
            Content = new TextBlock { Text = ViewModel.ResetMessage, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = TroubleshootingViewModel.ConfirmReset,
            CloseButtonText = TroubleshootingViewModel.CancelReset,
            DefaultButton = ContentDialogButton.Close,
        };
        try
        {
            if (await confirm.ShowAsync() == ContentDialogResult.Primary) await ViewModel.ResetCommand.ExecuteAsync(null);
        }
        finally
        {
            asking = false;
        }
    }
}
