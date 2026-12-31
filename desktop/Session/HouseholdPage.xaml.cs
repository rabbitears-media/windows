using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>An adult in several households picks the one this device shows.</summary>
public sealed partial class HouseholdPage : SessionPage
{
    public HouseholdPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Households.Focus(FocusState.Programmatic);
    }

    public HouseholdViewModel ViewModel => (HouseholdViewModel)Parameter!;

    private void OnChoose(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HouseholdRow row) Submit.Run(ViewModel.ChooseCommand, row);
    }
}
