using System.ComponentModel;
using RabbitEars.Core.Session;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>Who's watching: a row of profiles, and a PIN pad for one that has a PIN.</summary>
public sealed partial class WhoPage : Page
{
    public WhoPage()
    {
        InitializeComponent();
    }

    public WhoViewModel ViewModel { get; private set; } = null!;

    public string WhoTitle => WhoViewModel.Title;

    public string PinHelp => WhoViewModel.PinHelp;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ViewModel = (WhoViewModel)e.Parameter;
        base.OnNavigatedTo(e);
        ViewModel.PropertyChanged += OnViewModelChanged;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelChanged;
        base.OnNavigatedFrom(e);
    }

    public static Visibility PadClosed(ProfileRow? pinProfile) => pinProfile is null ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility NoPinError(string? error) => string.IsNullOrEmpty(error) ? Visibility.Visible : Visibility.Collapsed;

    private void OnLoaded(object sender, RoutedEventArgs e) => FocusPrimary();

    // The pad takes the focus as it opens, and the profiles take it back as it closes.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WhoViewModel.PinProfile)) FocusPrimary();
    }

    private void FocusPrimary()
    {
        if (ViewModel.PinProfile is null) TvFocus.LaterFirst(Tiles);
        else TvFocus.Later(FirstKey);
    }

    private void OnChoose(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ProfileRow profile && ViewModel.ChooseCommand.CanExecute(profile)) ViewModel.ChooseCommand.Execute(profile);
    }
}
