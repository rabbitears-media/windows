using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class SelectionBar : UserControl
{
    public static readonly DependencyProperty SelectionProperty = DependencyProperty.Register(
        nameof(Selection), typeof(LibrarySelection), typeof(SelectionBar), new PropertyMetadata(null, (bar, _) => ((SelectionBar)bar).Bindings?.Update()));

    public SelectionBar() => InitializeComponent();

    public LibrarySelection? Selection
    {
        get => (LibrarySelection?)GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    public string CountText(int count) => $"{count:N0} selected";

    public string AllLabel(bool allPicked) => allPicked ? "Deselect all" : "Select all";

    public bool HasPicks(int count) => count > 0;

    private static async Task Tell(Task<string?> run)
    {
        if (await run is { } notice) Toasts.Show(notice);
    }

    private void OnSelectAll(object sender, RoutedEventArgs e) => SelectAll();

    private void SelectAll()
    {
        if (Selection is { Gathering: false } selection) _ = Tell(selection.ToggleAllAsync());
    }

    private void OnWatched(object sender, RoutedEventArgs e) => _ = Tell(Selection!.MarkWatchedAsync(true));

    private void OnUnwatched(object sender, RoutedEventArgs e) => _ = Tell(Selection!.MarkWatchedAsync(false));

    private void OnPlaylist(object sender, RoutedEventArgs e)
    {
        if (Selection?.Adds is { } adds) AddMenu.AddToPlaylist(this, adds);
    }

    private void OnStation(object sender, RoutedEventArgs e)
    {
        if (Selection?.Adds is { } adds) AddMenu.AddToStation(this, adds);
    }

    private void OnDone(object sender, RoutedEventArgs e) => Selection?.End();

    private void FillFor(object sender, object e)
    {
        var menu = (MenuFlyout)sender;
        menu.Items.Clear();
        foreach (var choice in Selection?.ForChoices ?? [])
        {
            if (choice.Audience is not { } audience) continue;
            var item = new MenuFlyoutItem { Text = choice.Name };
            item.Click += (clicked, args) => _ = Tell(Selection!.MarkForAsync(audience));
            menu.Items.Add(item);
        }
    }

    private void OnDoneKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!Listening) return;
        args.Handled = true;
        Selection!.End();
    }

    private void OnSelectAllKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!Listening) return;
        args.Handled = true;
        SelectAll();
    }

    /// <summary>Selecting, with no flyout or dialog over the page, which Esc and Ctrl+A belong to.</summary>
    private bool Listening => Selection?.Active == true && VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Count == 0;
}
