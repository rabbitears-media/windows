using RabbitEars.Core.Session;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>Which household this Xbox is in, for an adult in several; focus starts on their own.</summary>
public sealed partial class HouseholdPage : Page
{
    public HouseholdPage()
    {
        InitializeComponent();
    }

    public HouseholdViewModel ViewModel { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ViewModel = (HouseholdViewModel)e.Parameter;
        base.OnNavigatedTo(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => TvFocus.LaterFirst(Households);

    private void OnChoose(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HouseholdRow household && ViewModel.ChooseCommand.CanExecute(household)) ViewModel.ChooseCommand.Execute(household);
    }
}
