using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class StationEditPage : ScreenPage
{
    public StationEditPage()
    {
        InitializeComponent();
    }

    public StationEditViewModel ViewModel => (StationEditViewModel)Screen!;

    public IReadOnlyList<Choice<PlaylistKind>> Kinds => StationEditViewModel.Kinds;

    public IReadOnlyList<Choice<StationOrder>> Orders => StationEditViewModel.Orders;

    public IReadOnlyList<Choice<StationInput_visibility>> Visibilities => StationEditViewModel.Visibilities;

    public IReadOnlyList<Choice<StationTiming>> Timings => StationEditViewModel.Timings;

    public string KindNote => StationEditViewModel.KindNote;

    public string VisibilityNote => StationEditViewModel.VisibilityNote;

    public string TimingNote => StationEditViewModel.TimingNote;

    public string RatingNote => StationEditViewModel.RatingNote;

    public string TimesNote => StationEditViewModel.TimesNote;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.PropertyChanged += OnViewModelChanged;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelChanged;
        base.OnNavigatedFrom(e);
    }

    private async void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(StationEditViewModel.AsksReschedule) || !ViewModel.AsksReschedule) return;
        var now = await StationDialogs.AskAsync(XamlRoot, StationText.RescheduleQuestion, StationText.RescheduleAnswers, "Now", "Later");
        await ViewModel.RescheduleAsync(now);
    }

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void ChooseKind(object sender, SelectionChangedEventArgs e)
    {
        if (((RadioButtons)sender).SelectedIndex is >= 0 and var index) ViewModel.Kind = Kinds[index].Value;
    }

    private void ChooseOrder(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is Choice<StationOrder> choice) ViewModel.Order = choice.Value;
    }

    private void ChooseVisibility(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is Choice<StationInput_visibility> choice) ViewModel.Visibility = choice.Value;
    }

    private void ChooseTiming(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is Choice<StationTiming> choice) ViewModel.Timing = choice.Value;
    }

    private void ChooseContinuous(object sender, RoutedEventArgs e) => ViewModel.ScheduleChosen = false;

    private void ChooseChosen(object sender, RoutedEventArgs e) => ViewModel.ScheduleChosen = true;

    private void RemoveRange(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is TimeRangeDraft range) ViewModel.RemoveTimeRangeCommand.Execute(range);
    }

    private void Save(object sender, RoutedEventArgs e) => ViewModel.SaveCommand.Execute(null);

    private void ChooseEdition(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EditionChoice choice) ViewModel.ChooseEditionCommand.Execute(choice);
    }

    private async void Delete(object sender, RoutedEventArgs e)
    {
        if (await StationDialogs.AskAsync(XamlRoot, ViewModel.DeleteQuestion, StationEditViewModel.DeleteMessage, "Delete", "Cancel", noIsDefault: true))
            ViewModel.DeleteCommand.Execute(null);
    }
}
