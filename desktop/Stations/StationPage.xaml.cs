using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core;
using RabbitEars.Core.Stations;
using RabbitEars.Ui;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace RabbitEars.Desktop;

public sealed partial class StationPage : ScreenPage
{
    // What the server takes.
    private static readonly string[] ImageTypes = [".jpg", ".jpeg", ".png", ".gif", ".webp"];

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

    private async void ChooseFile(object sender, RoutedEventArgs e)
    {
        ImageFlyout.Hide();
        if (App.Window is not { } window) return;
        byte[]? bytes = null;
        try
        {
            var picker = new FileOpenPicker();
            foreach (var type in ImageTypes) picker.FileTypeFilter.Add(type);
            InitializeWithWindow.Initialize(picker, Win32Interop.GetWindowFromWindowId(window.AppWindow.Id));
            if (await picker.PickSingleFileAsync() is not { } file) return;
            using var stream = await file.OpenStreamForReadAsync();
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            bytes = copy.ToArray();
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // An unreadable file goes on as none, which the view model refuses as no image.
        }
        await ViewModel.SetImageFromFileAsync(bytes, "application/octet-stream");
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
