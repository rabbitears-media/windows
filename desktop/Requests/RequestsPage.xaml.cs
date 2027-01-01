using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Requests;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>Requests' Browse: the rows of titles to ask for, or what a search finds, and a tab to My requests.</summary>
public sealed partial class RequestsPage : ScreenPage
{
    public RequestsPage()
    {
        InitializeComponent();
        Tabs.SelectedItem = Tabs.Items[0];
    }

    public RequestsBrowseViewModel ViewModel => (RequestsBrowseViewModel)Screen!;

    public string PageTitle => RequestsText.Title;

    public string BrowseTab => RequestsText.BrowseTab;

    public string MineTab => RequestsText.MineTab;

    public string SearchLabel => RequestsText.SearchLabel;

    public string SearchPlaceholder => RequestsText.SearchPlaceholder;

    private void OnLoaded(object sender, RoutedEventArgs e) => QueryBox.Focus(FocusState.Programmatic);

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void ChooseView(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.Items.IndexOf(sender.SelectedItem) == 1) ViewModel.OpenMineCommand.Execute(null);
    }
}
