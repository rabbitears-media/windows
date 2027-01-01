using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Requests;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>Requests' My requests: what the profile asked for, each with Withdraw, and a tab to Browse.</summary>
public sealed partial class MyRequestsPage : ScreenPage
{
    public MyRequestsPage()
    {
        InitializeComponent();
        Tabs.SelectedItem = Tabs.Items[1];
    }

    public MyRequestsViewModel ViewModel => (MyRequestsViewModel)Screen!;

    public string PageTitle => RequestsText.Title;

    public string BrowseTab => RequestsText.BrowseTab;

    public string MineTab => RequestsText.MineTab;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void ChooseView(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.Items.IndexOf(sender.SelectedItem) == 0) ViewModel.OpenBrowseCommand.Execute(null);
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is RequestRow row) ViewModel.OpenCommand.Execute(row);
    }

    private void OnWithdraw(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is RequestRow row) Submit.Run(ViewModel.WithdrawCommand, row);
    }
}
