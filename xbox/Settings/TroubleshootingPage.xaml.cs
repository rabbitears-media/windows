using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Xbox;

/// <summary>This Xbox's details and last errors, and a button that sends them to the server's log.</summary>
public sealed partial class TroubleshootingPage : ScreenPage
{
    public TroubleshootingPage()
    {
        InitializeComponent();
    }

    public TroubleshootingViewModel ViewModel => (TroubleshootingViewModel)Screen!;

    public string PageTitle => TroubleshootingViewModel.Title;

    public string ErrorsCaption => TroubleshootingViewModel.ErrorsCaption;

    public string SendText => TroubleshootingViewModel.SendText;
}
