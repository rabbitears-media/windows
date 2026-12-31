using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Xbox;

/// <summary>The services the server uses, each with its notice and host.</summary>
public sealed partial class CreditsPage : ScreenPage
{
    public CreditsPage()
    {
        InitializeComponent();
    }

    public CreditsViewModel ViewModel => (CreditsViewModel)Screen!;

    public string PageTitle => CreditsViewModel.Title;

    public string SourcesCaption => CreditsViewModel.SourcesCaption;
}
