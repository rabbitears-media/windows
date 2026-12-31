using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Xbox;

/// <summary>The household's name, its adults and its kids, as rows the controller moves down.</summary>
public sealed partial class HouseholdSettingsPage : ScreenPage
{
    public HouseholdSettingsPage()
    {
        InitializeComponent();
    }

    public HouseholdSettingsViewModel ViewModel => (HouseholdSettingsViewModel)Screen!;

    public string PageTitle => HouseholdSettingsViewModel.Title;

    public string NameLabel => HouseholdSettingsViewModel.NameLabel;

    public string AdultsCaption => HouseholdSettingsViewModel.AdultsCaption;

    public string KidsCaption => HouseholdSettingsViewModel.KidsCaption;
}
