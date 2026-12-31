using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>Settings' Household: its name and members; for its own adult also renaming, offers either way, and Share a Profile.</summary>
public sealed partial class HouseholdSettingsPage : ScreenPage
{
    private bool dialogShown;

    public HouseholdSettingsPage()
    {
        InitializeComponent();
    }

    public HouseholdSettingsViewModel ViewModel => (HouseholdSettingsViewModel)Screen!;

    public string PageTitle => HouseholdSettingsViewModel.Title;

    public string NameLabel => HouseholdSettingsViewModel.NameLabel;

    public string RenameText => HouseholdSettingsViewModel.RenameText;

    public string AdultsCaption => HouseholdSettingsViewModel.AdultsCaption;

    public string KidsCaption => HouseholdSettingsViewModel.KidsCaption;

    public string OffersCaption => HouseholdSettingsViewModel.OffersCaption;

    public string ShareText => HouseholdSettingsViewModel.ShareText;

    public string WebText => HouseholdSettingsViewModel.WebText;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is OfferRow offer) Submit.Run(ViewModel.AcceptOfferCommand, offer);
    }

    private void OnDecline(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is OfferRow offer) Submit.Run(ViewModel.DeclineOfferCommand, offer);
    }

    private void OnWithdraw(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is SentOfferRow offer) Submit.Run(ViewModel.WithdrawOfferCommand, offer);
    }

    // One dialog at a time: a second ShowAsync on the same window throws.
    private async void OnShare(object sender, RoutedEventArgs e)
    {
        if (dialogShown) return;
        dialogShown = true;
        try
        {
            await new ShareProfileDialog(ViewModel.CreateShareProfile()) { XamlRoot = XamlRoot }.ShowAsync();
        }
        finally
        {
            dialogShown = false;
        }
    }
}
