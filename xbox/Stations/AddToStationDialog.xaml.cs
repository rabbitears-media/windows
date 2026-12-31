using System.ComponentModel;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>Add to station: choose one of the profile's stations to put a title in, then answer Reschedule now?; it closes once answered.</summary>
public sealed partial class AddToStationDialog : ContentDialog
{
    public AddToStationDialog(AddToStationViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ViewModel.PropertyChanged += OnChanged;
        Closed += OnClosed;
        _ = ViewModel.AppearAsync();
    }

    public AddToStationViewModel ViewModel { get; }

    public string RescheduleQuestion => StationText.RescheduleQuestion;

    public string RescheduleAnswers => StationText.RescheduleAnswers;

    /// <summary>The stations show until an edition or the reschedule is asked.</summary>
    public Visibility ChoosesStation(bool asksEdition, bool asksReschedule) => Show.If(!asksEdition && !asksReschedule);

    private void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        ViewModel.PropertyChanged -= OnChanged;
        ViewModel.Dispose();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AddToStationViewModel.IsDone) && ViewModel.IsDone) Hide();
        else if (e.PropertyName == nameof(AddToStationViewModel.AsksReschedule) && ViewModel.AsksReschedule) Now.Focus(FocusState.Programmatic);
    }

    private void OnStation(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StationChoice choice) ViewModel.AddCommand.Execute(choice);
    }

    private void OnEdition(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EditionChoice choice) ViewModel.ChooseEditionCommand.Execute(choice);
    }
}
