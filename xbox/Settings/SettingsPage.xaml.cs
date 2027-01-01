using System.Collections.Specialized;
using System.ComponentModel;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>
/// Settings in the TV clients' three levels, the level focus is on at the left and what it opens
/// at the right: the page routes the controller to <see cref="SettingsLevels"/> and puts focus on
/// the line it names. B comes out a level, and leaves Settings from the sections.
/// </summary>
public sealed partial class SettingsPage : ScreenPage
{
    public SettingsPage()
    {
        InitializeComponent();
        PreviewKeyDown += OnKey;
    }

    public SettingsViewModel ViewModel => (SettingsViewModel)Screen!;

    /// <summary>Made as the page is shown, before it loads.</summary>
    public SettingsLevels Levels { get; private set; } = null!;

    private ListView Active => Levels.RightActive ? RightList : LeftList;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Levels = new SettingsLevels(ViewModel);
        Levels.PropertyChanged += OnLevelsChanged;
        Levels.Left.CollectionChanged += OnLinesChanged;
        Levels.Right.CollectionChanged += OnLinesChanged;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        Levels.PropertyChanged -= OnLevelsChanged;
        Levels.Left.CollectionChanged -= OnLinesChanged;
        Levels.Right.CollectionChanged -= OnLinesChanged;
        Levels.Dispose();
        base.OnNavigatedFrom(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => FocusLine(always: true);

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Right or VirtualKey.GamepadDPadRight or VirtualKey.GamepadLeftThumbstickRight)
        {
            e.Handled = true;
            Levels.Enter();
        }
        else if (e.Key is VirtualKey.Left or VirtualKey.GamepadDPadLeft or VirtualKey.GamepadLeftThumbstickLeft)
        {
            e.Handled = true;
            Levels.Leave();
        }
        // Handled, B raises no Back, so the shell stays on Settings.
        else if (e.Key is VirtualKey.GamepadB or VirtualKey.Escape) e.Handled = Levels.Leave();
    }

    private void OnLine(object sender, ItemClickEventArgs e)
    {
        if (ReferenceEquals(sender, Active)) Levels.Select();
    }

    private void OnLineFocus(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, Active) && e.OriginalSource is ListViewItem item) Levels.Focused(Active.IndexFromContainer(item));
    }

    private void OnLevelsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingsLevels.Level) or nameof(SettingsLevels.Focus)) FocusLine(always: true);
    }

    // A line redrawn under focus takes its container with it; a redraw while focus is up in the shell leaves it there.
    private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e) => FocusLine(always: false);

    // Once laid out, the active list's line Levels names takes focus.
    private void FocusLine(bool always) =>
        _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
        {
            var focused = FocusManager.GetFocusedElement() as DependencyObject;
            if (!always && focused is not null && !Within(focused, this)) return;
            if (Active.ContainerFromIndex(Levels.Focus) is ListViewItem line && !ReferenceEquals(line, focused)) line.Focus(FocusState.Programmatic);
        });

    private static bool Within(DependencyObject element, DependencyObject root)
    {
        for (var at = element; at is not null; at = VisualTreeHelper.GetParent(at))
            if (ReferenceEquals(at, root)) return true;
        return false;
    }
}
