using System.ComponentModel;
using System.Collections.Specialized;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>The profile's preferences, this Xbox's, and About, as rows the controller moves down; each saves as it changes.</summary>
public sealed partial class SettingsPage : ScreenPage
{
    private readonly List<Action> pickers = [];

    public SettingsPage()
    {
        InitializeComponent();
    }

    public SettingsViewModel ViewModel => (SettingsViewModel)Screen!;

    public string AutoplayDetail => SettingsViewModel.AutoplayDetail;

    public string IntroDetail => SettingsViewModel.IntroDetail;

    public string CreditsDetail => SettingsViewModel.CreditsDetail;

    public string HideKidsContentDetail => SettingsViewModel.HideKidsContentDetail;

    public string HomeRowsNote => SettingsViewModel.HomeRowsNote;

    public string SkipPinDetail => SettingsViewModel.SkipPinDetail;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var model = ViewModel;
        Pick(SkipForwardBox, () => SettingsViewModel.SkipChoices, () => model.SkipForwardSeconds, v => model.SkipForwardSeconds = v);
        Pick(SkipBackBox, () => SettingsViewModel.SkipChoices, () => model.SkipBackSeconds, v => model.SkipBackSeconds = v);
        Pick(IntroBox, () => SettingsViewModel.IntroChoices, () => model.IntroSkip, v => model.IntroSkip = v);
        Pick(CreditsBox, () => SettingsViewModel.CreditsChoices, () => model.CreditsSkip, v => model.CreditsSkip = v);
        Pick<string>(AudioBox, () => model.AudioLanguages, () => model.AudioLanguage, v => model.AudioLanguage = v);
        Pick<string>(SubtitleBox, () => model.SubtitleLanguages, () => model.SubtitleLanguage, v => model.SubtitleLanguage = v);
        BuildColors();
        RefreshPickers();
        model.PropertyChanged += OnViewModelChanged;
        model.AudioLanguages.CollectionChanged += OnLanguagesChanged;
        model.SubtitleLanguages.CollectionChanged += OnLanguagesChanged;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        var model = ViewModel;
        model.PropertyChanged -= OnViewModelChanged;
        model.AudioLanguages.CollectionChanged -= OnLanguagesChanged;
        model.SubtitleLanguages.CollectionChanged -= OnLanguagesChanged;
        base.OnNavigatedFrom(e);
    }

    private void Pick<T>(ComboBox box, Func<IReadOnlyList<Choice<T>>> choices, Func<T> get, Action<T> set) =>
        pickers.Add(new ChoicePicker<T>(box, choices, get, set).Refresh);

    private void RefreshPickers()
    {
        foreach (var refresh in pickers) refresh();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        RefreshPickers();
        if (e.PropertyName == nameof(SettingsViewModel.Color)) RefreshColors();
    }

    private void OnLanguagesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshPickers();

    private void BuildColors()
    {
        var style = (Style)Application.Current.Resources["SettingsColorDisc"];
        foreach (var choice in SettingsViewModel.Colors)
        {
            var disc = new Button { Style = style, Background = SessionLook.Tile(choice.Value), Tag = choice.Value };
            AutomationProperties.SetName(disc, choice.Label);
            disc.Click += OnColor;
            ColorRow.Children.Add(disc);
        }
        RefreshColors();
    }

    // The current color's disc carries a check.
    private void RefreshColors()
    {
        var icons = (FontFamily)Application.Current.Resources["IconFont"];
        foreach (var child in ColorRow.Children)
        {
            var disc = (Button)child;
            var current = string.Equals((string)disc.Tag, ViewModel.Color, StringComparison.OrdinalIgnoreCase);
            disc.Content = current ? new FontIcon { FontFamily = icons, FontSize = 36, Glyph = "\uE73E" } : null;
        }
    }

    private void OnColor(object sender, RoutedEventArgs e) => ViewModel.Color = (string)((Button)sender).Tag;

    private void OnLoaded(object sender, RoutedEventArgs e) => TvFocus.Later(AutoplaySwitch);

    private static HomeRowChoice RowOf(object sender) => (HomeRowChoice)((FrameworkElement)sender).DataContext;

    private void OnToggleRow(object sender, RoutedEventArgs e) => ViewModel.ToggleHomeRowCommand.Execute(RowOf(sender));

    private void OnMoveRowUp(object sender, RoutedEventArgs e) => ViewModel.MoveHomeRowUpCommand.Execute(RowOf(sender));

    private void OnMoveRowDown(object sender, RoutedEventArgs e) => ViewModel.MoveHomeRowDownCommand.Execute(RowOf(sender));
}
