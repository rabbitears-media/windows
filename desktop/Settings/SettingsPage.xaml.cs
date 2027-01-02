using System.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>
/// Settings as a Mac lists them: its sections on the left in three groups, the one chosen beside them.
/// Browsing, Playback, Account and This device are drawn here; the rest are their own pages, shown in
/// PaneFrame with the screen the view model keeps for them.
/// </summary>
public sealed partial class SettingsPage : ScreenPage
{
    private readonly List<Action> refreshers = [];
    private bool dialogShown;
    private bool listing;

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
        Pick(SubtitleModeBox, SettingsViewModel.SubtitleModes, () => model.SubtitleMode, v => model.SubtitleMode = v);
        foreach (var choice in SettingsViewModel.Colors) Swatches.Children.Add(Swatch(choice));
        model.PropertyChanged += OnChanged;
        ShowColor();
        ShowSections();
        ShowPane();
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
        switch (e.PropertyName)
        {
            case nameof(SettingsViewModel.Sections) or nameof(SettingsViewModel.FriendsBadge) or nameof(SettingsViewModel.HouseholdBadge)
                or nameof(SettingsViewModel.FriendsLabel) or nameof(SettingsViewModel.HouseholdLabel):
                ShowSections();
                break;
            case nameof(SettingsViewModel.Pane):
                ShowPane();
                break;
        }
    }

    /// <summary>Lists the sections anew, a rule between groups, keeping the one chosen and the focus on it.</summary>
    private void ShowSections()
    {
        var focused = XamlRoot is { } root && FocusManager.GetFocusedElement(root) is ListViewItem item && SectionList.Items.Contains(item);
        listing = true;
        try
        {
            SectionList.Items.Clear();
            var groups = ViewModel.Sections;
            for (var g = 0; g < groups.Count; g++)
            {
                if (g > 0) SectionList.Items.Add(Rule());
                foreach (var section in groups[g]) SectionList.Items.Add(SectionItem(section));
            }
        }
        finally
        {
            listing = false;
        }
        SelectPane();
        if (focused && SectionList.SelectedItem is ListViewItem chosen) chosen.Focus(FocusState.Programmatic);
    }

    private static ListViewItem Rule()
    {
        var rule = new ListViewItem
        {
            MinHeight = 0,
            Padding = new Thickness(12, 6, 12, 6),
            IsEnabled = false,
            IsTabStop = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new Border { Height = 1, Background = Resource<Brush>("RaisedBrush") },
        };
        AutomationProperties.SetAccessibilityView(rule, AccessibilityView.Raw);
        return rule;
    }

    // The section's glyph in its group's color, its name, then a count of what waits or, on What's new, the app's version.
    private ListViewItem SectionItem(SettingsSection section)
    {
        var model = ViewModel;
        var title = model.SectionTitle(section);
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new FontIcon
        {
            FontFamily = Resource<FontFamily>("IconFont"),
            FontSize = 16,
            Glyph = SectionGlyph(section),
            Foreground = SessionLook.Fill(Tint(section)),
        });
        row.Children.Add(Cell(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, Foreground = Resource<Brush>("TextBrush") }, 1));
        var badge = section switch
        {
            SettingsSection.Friends => model.FriendsBadge,
            SettingsSection.Household => model.HouseholdBadge,
            _ => null,
        };
        if (badge is not null)
        {
            row.Children.Add(Cell(new Border
            {
                Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Background = Resource<Brush>("DangerBrush"),
                CornerRadius = new CornerRadius(9),
                Child = new TextBlock { Text = badge, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White) },
            }, 2));
        }
        if (section == SettingsSection.WhatsNew)
            row.Children.Add(Cell(new TextBlock { Text = model.AppVersion, VerticalAlignment = VerticalAlignment.Center, Foreground = Resource<Brush>("SubtleTextBrush") }, 2));
        var item = new ListViewItem { Tag = section, Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(item, section switch
        {
            SettingsSection.Friends => model.FriendsLabel,
            SettingsSection.Household => model.HouseholdLabel,
            SettingsSection.WhatsNew => $"{title}, {model.AppVersion}",
            _ => title,
        });
        return item;
    }

    private static FrameworkElement Cell(FrameworkElement element, int column)
    {
        Grid.SetColumn(element, column);
        return element;
    }

    private static T Resource<T>(string key) => (T)Application.Current.Resources[key];

    private static string SectionGlyph(SettingsSection section) => section switch
    {
        SettingsSection.Browsing => "\uECA5",
        SettingsSection.Downloads => "\uE896",
        SettingsSection.Playback => "\uE768",
        SettingsSection.Account => "\uE77B",
        SettingsSection.Friends => "\uE716",
        SettingsSection.Household => "\uE80F",
        SettingsSection.Device => "\uE772",
        SettingsSection.Credits => "\uE8A5",
        SettingsSection.Troubleshooting => "\uE90F",
        _ => "\uEA80",
    };

    // One color for each of the three groups, as on a Mac.
    private static string Tint(SettingsSection section) => section switch
    {
        SettingsSection.Browsing or SettingsSection.Downloads or SettingsSection.Playback => "#7FB0E8",
        SettingsSection.Account or SettingsSection.Friends or SettingsSection.Household or SettingsSection.Device => "#F2B33D",
        _ => "#C7C7CC",
    };

    private void SelectPane()
    {
        listing = true;
        try
        {
            SectionList.SelectedItem = SectionList.Items.OfType<ListViewItem>().FirstOrDefault(i => i.Tag is SettingsSection s && s == ViewModel.Pane);
        }
        finally
        {
            listing = false;
        }
    }

    private void OnSectionChosen(object sender, SelectionChangedEventArgs e)
    {
        if (listing) return;
        if (SectionList.SelectedItem is ListViewItem { Tag: SettingsSection section }) ViewModel.Pane = section;
        // A section stays chosen: Ctrl+click does not leave the list without one.
        else SelectPane();
    }

    /// <summary>Shows the section chosen: drawn here, or its own page in PaneFrame with the screen the view model made for it.</summary>
    private void ShowPane()
    {
        var model = ViewModel;
        var pane = model.Pane;
        SelectPane();
        PaneTitle.Text = model.SectionTitle(pane);
        BrowsingPane.Visibility = Show.If(pane == SettingsSection.Browsing);
        PlaybackPane.Visibility = Show.If(pane == SettingsSection.Playback);
        AccountPane.Visibility = Show.If(pane == SettingsSection.Account);
        DevicePane.Visibility = Show.If(pane == SettingsSection.Device);
        InlinePanes.Visibility = Show.If(model.PaneRoute is null);
        InlinePanes.ChangeView(null, 0, null, true);
        PaneFrame.Visibility = Show.If(model.PaneRoute is not null);
        if (model.PaneRoute is { } route)
        {
            PaneFrame.Navigate(Pages.For(route), model.PaneScreen);
            PaneFrame.BackStack.Clear();
        }
        else
        {
            PaneFrame.Content = null;
        }
    }

    // Toggled follows IsOn set for a row shown anew too; only a switch that differs from its row is the person's.
    private void OnToggleRow(object sender, RoutedEventArgs e)
    {
        var toggle = (ToggleSwitch)sender;
        if (toggle.DataContext is not HomeRowChoice row || toggle.IsOn == row.Enabled) return;
        Submit.Run(ViewModel.ToggleHomeRowCommand, row);
        // A row the save refused is left as it was, and so goes its switch.
        if (ReferenceEquals(toggle.DataContext, row)) toggle.IsOn = row.Enabled;
    }

    private void OnHomeRowsDragged(ListViewBase sender, DragItemsCompletedEventArgs e)
    {
        if (e.DropResult == global::Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move) Submit.Run(ViewModel.SaveHomeRowOrderCommand);
    }

    // Move up and Move down, for the keyboard and wherever a drag is awkward.
    private void OnHomeRowMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        var list = (ListViewBase)sender;
        if (ItemUnder.Of(list, e.OriginalSource) is not HomeRowChoice row || list.ContainerFromItem(row) is not FrameworkElement at) return;
        e.Handled = true;
        var rows = ViewModel.HomeRows;
        var index = rows.IndexOf(row);
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuFlyoutItem { Text = "Move up", Command = ViewModel.MoveHomeRowUpCommand, CommandParameter = row, IsEnabled = index > 0 });
        menu.Items.Add(new MenuFlyoutItem { Text = "Move down", Command = ViewModel.MoveHomeRowDownCommand, CommandParameter = row, IsEnabled = index < rows.Count - 1 });
        if (e.TryGetPosition(at, out var point)) menu.ShowAt(at, point);
        else menu.ShowAt(at);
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
