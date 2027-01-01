using Microsoft.UI.Xaml;
using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>An adult in several households picks the one this device shows.</summary>
public sealed partial class HouseholdPage : SessionPage
{
    public HouseholdPage()
    {
        InitializeComponent();
        // The adult's own, which the server lists first, is chosen until another is.
        Loaded += (_, _) =>
        {
            Households.SelectedIndex = 0;
            Households.Focus(FocusState.Programmatic);
        };
    }

    public HouseholdViewModel ViewModel => (HouseholdViewModel)Parameter!;

    private bool Idle(bool busy) => !busy;

    private void OnContinue(object sender, RoutedEventArgs e)
    {
        if (Households.SelectedItem is HouseholdRow row) Submit.Run(ViewModel.ChooseCommand, row);
    }
}
