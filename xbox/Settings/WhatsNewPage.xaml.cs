using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Xbox;

/// <summary>The app's changelog, newest day first, as rows the controller moves down.</summary>
public sealed partial class WhatsNewPage : ScreenPage
{
    public WhatsNewPage()
    {
        InitializeComponent();
    }

    public WhatsNewViewModel ViewModel => (WhatsNewViewModel)Screen!;

    public string PageTitle => WhatsNewViewModel.Title;

    public string EmptyText => WhatsNewViewModel.Empty;
}
