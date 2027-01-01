using RabbitEars.Core.Requests;
using RabbitEars.Ui;
using Windows.UI.Xaml;

namespace RabbitEars.Xbox;

/// <summary>Requests' My requests: what the profile asked for as rows the controller moves down, each to open or Withdraw.</summary>
public sealed partial class MyRequestsPage : ScreenPage
{
    public MyRequestsPage()
    {
        InitializeComponent();
    }

    public MyRequestsViewModel ViewModel => (MyRequestsViewModel)Screen!;

    public string PageTitle => RequestsText.Title;

    public string BrowseTab => RequestsText.BrowseTab;

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is RequestRow row) ViewModel.OpenCommand.Execute(row);
    }

    private void OnWithdraw(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is RequestRow row && ViewModel.WithdrawCommand.CanExecute(row)) ViewModel.WithdrawCommand.Execute(row);
    }
}
