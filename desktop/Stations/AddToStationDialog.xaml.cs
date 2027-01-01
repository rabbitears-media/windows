using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;

namespace RabbitEars.Desktop;

/// <summary>Add to station: the dialog over <see cref="AddToStationViewModel"/>, which asks Reschedule now? in place once the title is in; the caller sets XamlRoot and shows it.</summary>
public sealed partial class AddToStationDialog : ContentDialog
{
    public AddToStationDialog(AddToStationViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ViewModel.PropertyChanged += OnChanged;
        Opened += (_, _) => _ = ViewModel.AppearAsync();
        Closed += (_, _) =>
        {
            ViewModel.PropertyChanged -= OnChanged;
            ViewModel.Dispose();
        };
    }

    public AddToStationViewModel ViewModel { get; }

    public string RescheduleQuestion => StationText.RescheduleQuestion;

    public string RescheduleAnswers => StationText.RescheduleAnswers;

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AddToStationViewModel.AsksReschedule) && ViewModel.AsksReschedule) Now.Focus(FocusState.Programmatic);
        else if (e.PropertyName == nameof(AddToStationViewModel.IsDone) && ViewModel.IsDone) Hide();
    }

    private void ChooseStation(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StationChoice choice) ViewModel.AddCommand.Execute(choice);
    }

    // The editor opens as its own page, made for the title, once this dialog is gone.
    private void NewStation(object sender, RoutedEventArgs e)
    {
        Hide();
        ViewModel.NewStationCommand.Execute(null);
    }

    private void ChooseEdition(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EditionChoice choice) ViewModel.ChooseEditionCommand.Execute(choice);
    }
}
