using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;

namespace RabbitEars.Desktop;

/// <summary>Signs in the TV that shows a code: the code, who asked, then Cancel or Link this TV.</summary>
public sealed partial class LinkTvDialog : ContentDialog
{
    public LinkTvDialog(LinkTvViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Opened += (_, _) => CodeBox.Focus(FocusState.Programmatic);
    }

    public LinkTvViewModel ViewModel { get; }

    public string NeedsAdultText => LinkTvViewModel.NeedsAdultText;

    private string CloseText(LinkTvStep step) => step == LinkTvStep.Done ? "Done" : "Close";

    private Visibility OnEntry(LinkTvStep step) => step is LinkTvStep.Entering or LinkTvStep.Found ? Visibility.Visible : Visibility.Collapsed;

    private Visibility OnFound(LinkTvStep step) => step == LinkTvStep.Found ? Visibility.Visible : Visibility.Collapsed;

    private Visibility OnDone(LinkTvStep step) => step == LinkTvStep.Done ? Visibility.Visible : Visibility.Collapsed;

    private Visibility OnNeedsAdult(LinkTvStep step) => step == LinkTvStep.NeedsAdult ? Visibility.Visible : Visibility.Collapsed;

    private void OnSwitchProfile(object sender, RoutedEventArgs e)
    {
        Hide();
        App.Session.SwitchProfile();
    }

    // The view model dashes the code as it is typed, which puts the caret back at the start.
    private void OnCodeChanged(object sender, TextChangedEventArgs e) => CodeBox.SelectionStart = CodeBox.Text.Length;
}
