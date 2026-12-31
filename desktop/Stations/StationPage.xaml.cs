using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core;
using RabbitEars.Core.Stations;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class StationPage : ScreenPage
{
    // The on-now marks and the "left" move with the clock, so the page ticks while it is shown.
    private readonly DispatcherQueueTimer clock;

    public StationPage()
    {
        InitializeComponent();
        clock = DispatcherQueue.CreateTimer();
        clock.Interval = TimeSpan.FromSeconds(30);
        clock.Tick += OnTick;
        Loaded += (_, _) => clock.Start();
        Unloaded += (_, _) => clock.Stop();
    }

    public StationViewModel ViewModel => (StationViewModel)Screen!;

    private void OnTick(DispatcherQueueTimer sender, object args) => ViewModel.Tick();

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private async void Rules(object sender, RoutedEventArgs e)
    {
        if (ViewModel.RulesNeedConfirmation
            && !await StationDialogs.AskAsync(XamlRoot, StationViewModel.UseRulesQuestion, StationViewModel.UseRulesWarning, "Use rules", "Cancel"))
            return;
        if (ViewModel.CreateRulesEditor() is not { } rules) return;
        await new SmartRulesDialog(rules) { XamlRoot = XamlRoot }.ShowAsync();
        if (!rules.IsDone || !rules.AsksReschedule) return;
        if (!await StationDialogs.AskAsync(XamlRoot, StationText.RescheduleQuestion, StationText.RescheduleAnswers, "Now", "Later")) return;
        try
        {
            await rules.RescheduleAsync();
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            await StationDialogs.SayAsync(XamlRoot, "Couldn’t reschedule", ScreenViewModel.Describe(failure));
        }
    }

    private void UseLink(object sender, RoutedEventArgs e)
    {
        ImageFlyout.Hide();
        _ = ViewModel.SetImageFromLinkAsync(ImageLink.Text);
    }

    private async void ChooseFromTitles(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.LoadArtChoicesAsync();
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            ImageFlyout.Hide();
            await StationDialogs.SayAsync(XamlRoot, "Couldn’t read the titles", ScreenViewModel.Describe(failure));
        }
    }

    private void ChooseArt(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ArtChoice choice) return;
        ImageFlyout.Hide();
        _ = ViewModel.SetImageFromChoiceAsync(choice);
    }
}
