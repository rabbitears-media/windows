using RabbitEars.Core.Settings;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>This Xbox's details and last errors, a button that sends them to the server's log, and Reset.</summary>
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

    public string SendText => TroubleshootingViewModel.SendText;

    public string ResetTitle => TroubleshootingViewModel.ResetTitle;

    public string ResetCallout => TroubleshootingViewModel.ResetCallout;

    public string ResetDetail => TroubleshootingViewModel.ResetDetail;

    /// <summary>Asks first, Cancel by default and on B.</summary>
    private async void OnReset(object sender, RoutedEventArgs e)
    {
        // One dialog at a time: a second ShowAsync throws.
        if (asking) return;
        asking = true;
        var confirm = new ContentDialog
        {
            Title = ViewModel.ResetQuestion,
            Content = ViewModel.ResetMessage,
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
