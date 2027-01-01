using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;
using Windows.Foundation;

namespace RabbitEars.Desktop;

/// <summary>What the browsing pages bind that a view model holds only as data: x:Bind functions.</summary>
public static class BrowseLook
{
    public static bool Not(bool value) => !value;

    /// <summary>Select shows while the kind offers it and the page shows its own titles, not a playlists, stations or collections view.</summary>
    public static Visibility Selects(bool offers, ListsView? view) => Show.If(offers && view is null);

    /// <summary>A list's picks show as its own multiple selection while selecting; a click opens a card otherwise.</summary>
    public static Microsoft.UI.Xaml.Controls.ListViewSelectionMode Choosing(bool selecting) =>
        selecting ? Microsoft.UI.Xaml.Controls.ListViewSelectionMode.Multiple : Microsoft.UI.Xaml.Controls.ListViewSelectionMode.None;

    /// <summary>The playlists and the new-playlist box show until an edition is asked for or the add is done.</summary>
    public static Visibility ChoosesPlaylist(bool asksEdition, bool done) => Show.If(!asksEdition && !done);

    public static double Fraction(double? value) => value ?? 0;

    /// <summary>Only an adult has playlists to add a title to.</summary>
    public static bool CanAddToPlaylist => App.Session.SignedIn?.Profile.Kind == AccountKind.Adult;

    /// <summary>A Next up tile plays at once; every other tile opens its page.</summary>
    public static bool PlaysOnClick(string? shelfKey) =>
        shelfKey?.StartsWith(HomeRowKind.Next_up.ToString(), StringComparison.Ordinal) == true;

    public static string SortLabel(LibrarySort sort, bool reversed) => $"{SortName(sort)}, {SortDirection(sort, reversed)}";

    private static string SortName(LibrarySort sort) => sort switch
    {
        LibrarySort.Title => "Title",
        LibrarySort.Released => "Released",
        LibrarySort.LastWatched => "Last watched",
        _ => "Recently added",
    };

    private static string SortDirection(LibrarySort sort, bool reversed) => sort switch
    {
        LibrarySort.Title => reversed ? "Z to A" : "A to Z",
        LibrarySort.LastWatched => reversed ? "longest ago first" : "most recent first",
        _ => reversed ? "oldest first" : "newest first",
    };

    public static string FilterLabel(int count) => count == 0 ? "Filter" : $"Filter ({count})";

    /// <summary>The Genre pick's current choice; null shows its placeholder, "Any genre".</summary>
    public static GenreChoice? Genre(IReadOnlyList<GenreChoice> genres, Guid? id) =>
        id is { } wanted ? genres.FirstOrDefault(g => g.Id == wanted) : null;

    public static AudienceChoice? AudienceOf(IReadOnlyList<AudienceChoice> choices, Audience? who) =>
        choices.FirstOrDefault(c => c.Audience == who);

    public static ForChoice? ForOf(IReadOnlyList<ForChoice> choices, Audience? setting) =>
        choices.FirstOrDefault(c => c.Audience == setting);

    /// <summary>The wash behind an occasion's page: its three colors fading out, as strongly and far as the occasion says.</summary>
    public static Brush Wash(OccasionLook? look)
    {
        if (look is null) return new SolidColorBrush(Colors.Transparent);
        var alpha = (byte)Math.Clamp(look.Strength * 255 / 200, 0, 255);
        var reach = Math.Clamp(look.Reach / 100.0, 0.2, 1.0);
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        brush.GradientStops.Add(new GradientStop { Color = Hex(look.Colors[0], alpha), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Hex(look.Colors[1], alpha), Offset = 0.4 * reach });
        brush.GradientStops.Add(new GradientStop { Color = Hex(look.Colors[2], (byte)(alpha * 0.6)), Offset = 0.8 * reach });
        brush.GradientStops.Add(new GradientStop { Color = Hex(look.Colors[2], 0), Offset = 1 });
        return brush;
    }

    private static global::Windows.UI.Color Hex(string hex, byte alpha) =>
        int.TryParse(hex.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? ColorHelper.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : ColorHelper.FromArgb(0, 0, 0, 0);
}
