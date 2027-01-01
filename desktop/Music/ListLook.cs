using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RabbitEars.Core.Music;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>What the music and YouTube pages bind that a view model holds only as data: x:Bind functions, and their Sort menu.</summary>
public static class ListLook
{
    private static readonly Brush Success = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0x30, 0xD1, 0x58));

    /// <summary>The list of a tab shows while its tab is chosen: <c>On(ViewModel.Tab, 'Albums')</c>.</summary>
    public static Visibility On(object tab, string name) => tab.ToString() == name ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Gold for the song playing, or a control that is on.</summary>
    public static Brush Accent(bool on) => (Brush)Application.Current.Resources[on ? "GoldBrush" : "TextBrush"];

    /// <summary>A collection's or channel's More shows while it has a row: Watch Together, or an adult's adds.</summary>
    public static Visibility More(bool canOpen) => Show.If(canOpen || AddMenu.IsAdult);

    public static string RepeatGlyph(RepeatMode mode) => mode == RepeatMode.One ? "\uE8ED" : "\uE8EE";

    public static Brush RepeatAccent(RepeatMode mode) => Accent(mode != RepeatMode.Off);

    /// <summary>A file detail's value: green for a good verdict, gold for a caution.</summary>
    public static Brush ToneBrush(AudioTone tone) => tone == AudioTone.Success ? Success : Accent(tone == AudioTone.Caution);

    public static string DetailsName(bool shown) => shown ? "Show album art" : "Show file details";

    /// <summary>Fills a Sort menu as it opens: each order, the chosen one checked; choosing it again reverses it.</summary>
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
    }
}
