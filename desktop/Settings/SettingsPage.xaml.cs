using System.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>The browsing profile's settings, each saved as it is changed, and this device's.</summary>
public sealed partial class SettingsPage : ScreenPage
{
    private readonly List<Action> refreshers = [];
    private bool dialogShown;

    public SettingsPage()
    {
        InitializeComponent();
    }

    public SettingsViewModel ViewModel => (SettingsViewModel)Screen!;

    public string HideKidsContentDetail => SettingsViewModel.HideKidsContentDetail;

    public string LinkTvDetail => SettingsViewModel.LinkTvDetail;

    public string AutoplayDetail => SettingsViewModel.AutoplayDetail;

    public string IntroDetail => SettingsViewModel.IntroDetail;

    public string CreditsDetail => SettingsViewModel.CreditsDetail;

    public string HomeRowsNote => SettingsViewModel.HomeRowsNote;

    public string SkipPinDetail => SettingsViewModel.SkipPinDetail;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var model = ViewModel;
        Pick(SkipForwardBox, SettingsViewModel.SkipChoices, () => model.SkipForwardSeconds, v => model.SkipForwardSeconds = v);
        Pick(SkipBackBox, SettingsViewModel.SkipChoices, () => model.SkipBackSeconds, v => model.SkipBackSeconds = v);
        Pick(IntroBox, SettingsViewModel.IntroChoices, () => model.IntroSkip, v => model.IntroSkip = v);
        Pick(CreditsBox, SettingsViewModel.CreditsChoices, () => model.CreditsSkip, v => model.CreditsSkip = v);
        Pick(AudioBox, model.AudioLanguages, () => model.AudioLanguage, v => model.AudioLanguage = v);
        Pick(SubtitleBox, model.SubtitleLanguages, () => model.SubtitleLanguage, v => model.SubtitleLanguage = v);
        foreach (var choice in SettingsViewModel.Colors) Swatches.Children.Add(Swatch(choice));
        model.PropertyChanged += OnChanged;
        ShowColor();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= OnChanged;
        base.OnNavigatedFrom(e);
    }

    private void Pick<T>(ComboBox box, IReadOnlyList<Choice<T>> choices, Func<T> get, Action<T> set) =>
        refreshers.Add(new Picker<T>(box, choices, get, set).Refresh);

    // A swatch is a button around a dot of the color, ringed while it is the profile's.
    private Button Swatch(Choice<string> choice)
    {
        var dot = new Ellipse { Width = 24, Height = 24, Fill = SessionLook.Fill(choice.Value), StrokeThickness = 3, Tag = choice.Value };
        var swatch = new Button { Padding = new Thickness(4), Background = new SolidColorBrush(Colors.Transparent), Content = dot };
        AutomationProperties.SetName(swatch, choice.Label);
        swatch.Click += (_, _) => ViewModel.Color = choice.Value;
        return swatch;
    }

    private void ShowColor()
    {
        var ring = new SolidColorBrush(Colors.White);
        var none = new SolidColorBrush(Colors.Transparent);
        foreach (var swatch in Swatches.Children.OfType<Button>())
        {
            var dot = (Ellipse)swatch.Content;
            dot.Stroke = string.Equals((string)dot.Tag, ViewModel.Color, StringComparison.OrdinalIgnoreCase) ? ring : none;
        }
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        foreach (var refresh in refreshers) refresh();
        ShowColor();
    }

    private void OnToggleRow(object sender, RoutedEventArgs e) => RunRow(sender, ViewModel.ToggleHomeRowCommand);

    private void OnMoveUp(object sender, RoutedEventArgs e) => RunRow(sender, ViewModel.MoveHomeRowUpCommand);

    private void OnMoveDown(object sender, RoutedEventArgs e) => RunRow(sender, ViewModel.MoveHomeRowDownCommand);

    private static void RunRow(object sender, System.Windows.Input.ICommand command)
    {
        if (((FrameworkElement)sender).Tag is HomeRowChoice row) Submit.Run(command, row);
    }

    private async void OnChangePassword(object sender, RoutedEventArgs e) => await ShowAsync(new ChangePasswordDialog(ViewModel.CreateChangePassword()));

    private async void OnLinkTv(object sender, RoutedEventArgs e) => await ShowAsync(new LinkTvDialog(ViewModel.CreateLinkTv()));

    private async void OnPin(object sender, RoutedEventArgs e) => await ShowAsync(new OwnPinDialog(ViewModel.CreatePin()));

    private async void OnDeleteAccount(object sender, RoutedEventArgs e) => await ShowAsync(new DeleteAccountDialog(ViewModel.CreateDeleteAccount()));

    private async void OnLeave(object sender, RoutedEventArgs e)
    {
        var confirm = new ContentDialog
        {
            Title = SettingsViewModel.LeaveTitle,
            Content = new TextBlock { Text = SettingsViewModel.LeaveMessage, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "Leave",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await ShowAsync(confirm) == ContentDialogResult.Primary) await ViewModel.LeaveCommand.ExecuteAsync(null);
    }

    // One dialog at a time: a second ShowAsync on the same window throws.
    private async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        if (dialogShown) return ContentDialogResult.None;
        dialogShown = true;
        dialog.XamlRoot = XamlRoot;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            dialogShown = false;
        }
    }
}
