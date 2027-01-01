using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>Settings' Downloads: how the profile's downloads are kept, the space they take, and each one to try again or remove.</summary>
public sealed partial class DownloadsPage : ScreenPage
{
    public DownloadsPage()
    {
        InitializeComponent();
    }

    public DownloadsViewModel ViewModel => (DownloadsViewModel)Screen!;

    public string PageTitle => DownloadsViewModel.Title;

    public string PlayDownloads => DownloadsViewModel.PlayDownloads;

    public string PlayDownloadsDetail => DownloadsViewModel.PlayDownloadsDetail;

    public string AskBig => DownloadsViewModel.AskBig;

    public string AskBigDetail => DownloadsViewModel.AskBigDetail;

    public string Everyone => DownloadsViewModel.Everyone;

    public string SpaceTitle => DownloadsViewModel.SpaceTitle;

    public string Downloaded => DownloadsViewModel.Downloaded;

    public string Empty => DownloadsViewModel.Empty;

    private void OnRetry(object sender, RoutedEventArgs e) => ViewModel.RetryCommand.Execute((DownloadRow)((Button)sender).Tag);

    private void OnRemove(object sender, RoutedEventArgs e) => ViewModel.RemoveRowCommand.Execute((DownloadRow)((Button)sender).Tag);
}
