using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playback;

namespace RabbitEars.Desktop;

/// <summary>The player's menus, filled as each opens: the quality, subtitle and chapter menus of the Apple players.</summary>
internal static class PlayerFlyouts
{
    /// <summary>A heading, then each option as "Original  1080p · 38 Mb/s  Direct play", the chosen one checked, a blocked one disabled, a divider after Auto.</summary>
    public static void Quality(MenuFlyout menu, PlaybackViewModel player)
    {
        menu.Items.Clear();
        menu.Items.Add(new MenuFlyoutItem { Text = player.QualityCaption, IsEnabled = false });
        foreach (var option in player.QualityOptions)
        {
            menu.Items.Add(new ToggleMenuFlyoutItem
            {
                Text = $"{option.Name}  {option.Detail}  {option.Trailing}",
                IsChecked = option.Selected,
                IsEnabled = !option.Blocked,
                Command = player.SelectQualityCommand,
                CommandParameter = option,
            });
            if (option.DividerAfter) menu.Items.Add(new MenuFlyoutSeparator());
        }
    }

    public static void Subtitles(MenuFlyout menu, PlaybackViewModel player)
    {
        menu.Items.Clear();
        foreach (var option in player.SubtitleOptions)
            menu.Items.Add(new ToggleMenuFlyoutItem
            {
                Text = option.Title,
                IsChecked = option.Selected,
                Command = player.SelectSubtitlesCommand,
                CommandParameter = option,
            });
    }

    /// <summary>Each chapter as "3 · Lighthouse Keeper  10:00", the one at the playhead checked.</summary>
    public static void Chapters(MenuFlyout menu, PlayerViewModel player)
    {
        menu.Items.Clear();
        foreach (var row in player.ChapterRows)
            menu.Items.Add(new ToggleMenuFlyoutItem
            {
                Text = $"{row.Label}  {TimeText.Clock(row.Start)}",
                IsChecked = row.Label == player.ChapterLine,
                Command = player.SeekToChapterCommand,
                CommandParameter = row,
            });
    }
}
