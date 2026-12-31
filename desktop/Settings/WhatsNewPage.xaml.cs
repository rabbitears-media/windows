using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>Settings' What's new: the app's own changelog, newest day first.</summary>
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
