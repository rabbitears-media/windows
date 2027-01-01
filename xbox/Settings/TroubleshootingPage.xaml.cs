using CommunityToolkit.Mvvm.Input;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>This Xbox's details and last errors, a button that sends them to the server's log, Clear cached data and Reset.</summary>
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

    public string ClearTitle => TroubleshootingViewModel.ClearTitle;

    private void OnClear(object sender, RoutedEventArgs e) =>
        _ = ConfirmAsync(TroubleshootingViewModel.ClearQuestion, ViewModel.ClearMessage, TroubleshootingViewModel.ConfirmClear, ViewModel.ClearCommand);

    private void OnReset(object sender, RoutedEventArgs e) =>
        _ = ConfirmAsync(ViewModel.ResetQuestion, ViewModel.ResetMessage, TroubleshootingViewModel.ConfirmReset, ViewModel.ResetCommand);

    /// <summary>Asks first, Cancel by default and on B.</summary>
    private async Task ConfirmAsync(string question, string message, string confirmText, IAsyncRelayCommand command)
    {
        // One dialog at a time: a second ShowAsync throws.
        if (asking) return;
        asking = true;
        var confirm = new ContentDialog
        {
            Title = question,
            Content = message,
            PrimaryButtonText = confirmText,
            CloseButtonText = TroubleshootingViewModel.CancelReset,
            DefaultButton = ContentDialogButton.Close,
        };
        try
        {
            if (await confirm.ShowAsync() == ContentDialogResult.Primary) await command.ExecuteAsync(null);
        }
        finally
        {
            asking = false;
        }
    }
}
