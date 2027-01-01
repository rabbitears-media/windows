using Microsoft.UI.Xaml;
using RabbitEars.Api.Models;
using RabbitEars.Core.Requests;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>A TMDB title's page in Requests: its state, Request, and the checklists of a collection's movies or a show's seasons.</summary>
public sealed partial class RequestTitlePage : ScreenPage
{
    public RequestTitlePage()
    {
        InitializeComponent();
    }

    public RequestTitleViewModel ViewModel => (RequestTitleViewModel)Screen!;

    public string RequestText => RequestsText.RequestText;

    public string ReasonLabel => RequestsText.ReasonLabel;

    public string SeasonsTitle => RequestsText.SeasonsTitle;

    public string SelectLabel => RequestsText.SelectLabel;

    public string SelectAll => RequestsText.SelectAll;

    public string SelectNone => RequestsText.SelectNone;

    public string LibraryLabel => RequestsText.StatusLabel(MediaRequestStatus.Available)!;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();
}
