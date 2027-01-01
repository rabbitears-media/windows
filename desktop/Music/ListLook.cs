using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Ui;
using Windows.System;

namespace RabbitEars.Desktop;

/// <summary>What the music and YouTube pages bind that a view model holds only as data: x:Bind functions, and their Sort menu.</summary>
public static class ListLook
{
    private static readonly Brush Success = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0x30, 0xD1, 0x58));

    /// <summary>The list of a tab shows while its tab is chosen: <c>On(ViewModel.Tab, 'Albums')</c>.</summary>
    public static Visibility On(object tab, string name) => tab.ToString() == name ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A tab's list shows while its tab is chosen and no Playlists, Stations or Collections view is in place of the titles.</summary>
    public static Visibility TabOn(object tab, string name, ListsView? view) => view is null ? On(tab, name) : Visibility.Collapsed;

    /// <summary>What belongs to the page's own titles (sort, filters, counts) shows while no list view is in place of them.</summary>
    public static Visibility Titles(ListsView? view) => Show.If(view is null);

    /// <summary>The Genre tag shows once the library names a genre: its Any entry is the first choice.</summary>
    public static Visibility Picks(int choices) => Show.If(choices > 1);

    public static Visibility Sortable(object? sort, ListsView? view) => Show.If(sort is not null && view is null);

    public static Visibility Busy(ListsView? view, bool loading) => Show.If(view is null && loading);

    public static Visibility Text(ListsView? view, string? text) => view is null ? Show.Text(text) : Visibility.Collapsed;

    public static Visibility Empty(ListsView? view, bool loading, string? error, int count) =>
        view is null ? ScreenState.Empty(loading, error, count) : Visibility.Collapsed;

    public static Visibility Filters(ListsView? view, int count) => view is null ? Show.Any(count) : Visibility.Collapsed;

    /// <summary>The lists host shows while a view is in place of the titles.</summary>
    public static Visibility Lists(ListsView? view) => Show.If(view is not null);

    /// <summary>One of the lists host's views shows while it is the one chosen: <c>Shows(Current, 'Stations')</c>.</summary>
    public static Visibility Shows(ListsView? view, string name) => Show.If(view?.ToString() == name);

    /// <summary>Gold for the song playing, or a control that is on.</summary>
    public static Brush Accent(bool on) => (Brush)Application.Current.Resources[on ? "GoldBrush" : "TextBrush"];

    /// <summary>A numbered song row's number: gold for the song playing.</summary>
    public static Brush NumberBrush(bool playing) => (Brush)Application.Current.Resources[playing ? "GoldBrush" : "SubtleTextBrush"];

    /// <summary>A song row's star: filled gold once the profile starred the song.</summary>
    public static string StarGlyph(bool on) => on ? "\uE735" : "\uE734";

    public static Brush StarBrush(bool on) => (Brush)Application.Current.Resources[on ? "GoldBrush" : "SubtleTextBrush"];

    public static string StarName(bool on) => on ? "Unfavorite" : "Favorite";

    /// <summary>Clear shows while Up next has songs of the listener's own, which a station's are not.</summary>
    public static Visibility Clearable(int count, bool tuned) => Show.If(count > 0 && !tuned);

    /// <summary>"Nothing is queued after this song." shows for an empty Up next of the listener's own.</summary>
    public static Visibility NothingQueued(int count, bool tuned) => Show.If(count == 0 && !tuned);

    /// <summary>A tuned station with no song in the air shows what it waits for in place of the artist.</summary>
    public static Visibility Waiting(bool tuned, bool hasSong) => Show.If(tuned && !hasSong);

    public static string RemoveName(string title) => $"Remove {title}";

    public static string RepeatGlyph(RepeatMode mode) => mode == RepeatMode.One ? "\uE8ED" : "\uE8EE";

    public static Brush RepeatAccent(RepeatMode mode) => Accent(mode != RepeatMode.Off);

    /// <summary>A file detail's value: green for a good verdict, gold for a caution.</summary>
    public static Brush ToneBrush(AudioTone tone) => tone == AudioTone.Success ? Success : Accent(tone == AudioTone.Caution);

    public static string DetailsName(bool shown) => shown ? "Show album art" : "Show file details";

    /// <summary>Fills a Sort menu as it opens: each order, the chosen one checked, then Reverse Order.</summary>
    public static void FillSort(MenuFlyout menu, ListSort? sort)
    {
        menu.Items.Clear();
        if (sort is null) return;
        foreach (var option in sort.Options)
            menu.Items.Add(new ToggleMenuFlyoutItem
            {
                Text = option.Title,
                IsChecked = option == sort.Chosen,
                Command = sort.ChooseCommand,
                CommandParameter = option,
            });
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new ToggleMenuFlyoutItem
        {
            Text = "Reverse Order",
            IsChecked = sort.Reversed,
            Command = sort.SetReversedCommand,
            CommandParameter = !sort.Reversed,
        });
    }

    /// <summary>Ctrl+Alt+1 to 9 choose the page's sorts in the order its menu lists them.</summary>
    public static void Accelerate(UIElement page, Func<ListSort?> sort)
    {
        for (var n = 1; n <= 9; n++)
        {
            var index = n - 1;
            var accelerator = new KeyboardAccelerator { Key = VirtualKey.Number1 + index, Modifiers = VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu };
            accelerator.Invoked += (_, e) =>
            {
                if (sort() is { } chosen && index < chosen.Options.Count) chosen.Choose(chosen.Options[index]);
                e.Handled = true;
            };
            page.KeyboardAccelerators.Add(accelerator);
        }
    }
}
