using RabbitEars.Core.Requests;
using RabbitEars.Ui;

namespace RabbitEars.Xbox;

/// <summary>Requests' Browse: a text box the on-screen keyboard fills over the rows of titles to ask for, or the titles a search finds, and a button to My requests.</summary>
public sealed partial class RequestsPage : ScreenPage
{
    public RequestsPage()
    {
        InitializeComponent();
    }

    public RequestsBrowseViewModel ViewModel => (RequestsBrowseViewModel)Screen!;

    public string PageTitle => RequestsText.Title;

    public string MineTab => RequestsText.MineTab;

    public string SearchLabel => RequestsText.SearchLabel;

    public string SearchPlaceholder => RequestsText.SearchPlaceholder;
}
