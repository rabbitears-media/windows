using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Core.YouTube;
using RabbitEars.Ui;
using Windows.UI.Xaml;

namespace RabbitEars.Xbox;

/// <summary>What the Xbox Movies, TV, Music and YouTube pages bind to switch between their titles and their Collections, Playlists and Stations: x:Bind functions.</summary>
public static class KindLook
{
    /// <summary>What belongs to the page's own titles (sort, filters, counts) shows while no list view is in place of them.</summary>
    public static Visibility Titles(ListsView? view) => Show.If(view is null);

    public static Visibility Lists(ListsView? view) => Show.If(view is not null);

    /// <summary>One of the lists host's views shows while it is the one chosen: <c>Shows(Current, 'Stations')</c>.</summary>
    public static Visibility Shows(ListsView? view, string name) => Show.If(view?.ToString() == name);

    public static Visibility Ready(ListsView? view, bool loading, string? error) =>
        view is null ? ScreenState.Ready(loading, error) : Visibility.Collapsed;

    public static Visibility Loading(ListsView? view, bool loading) => Show.If(view is null && loading);

    public static Visibility Text(ListsView? view, string? text) => view is null ? Show.Text(text) : Visibility.Collapsed;

    public static Visibility Empty(ListsView? view, bool loading, string? error, int count) =>
        view is null ? ScreenState.Empty(loading, error, count) : Visibility.Collapsed;

    /// <summary>The Movies or TV tab in view: Titles, Collections, Playlists, Stations.</summary>
    public static int LibraryTabIndex(ListsView? view) => view is { } chosen ? (int)chosen + 1 : 0;

    /// <summary>The Music tab in view: Albums, Artists, Songs, Playlists, Stations.</summary>
    public static int MusicTabIndex(MusicTab tab, ListsView? view) => view is { } chosen ? MusicTabs + (int)chosen - 1 : (int)tab;

    /// <summary>The YouTube tab in view: Videos, Channels, Playlists, Stations.</summary>
    public static int YouTubeTabIndex(YouTubeTab tab, ListsView? view) => view is { } chosen ? YouTubeTabs + (int)chosen - 1 : (int)tab;

    /// <summary>The tabs that are the page's own, before its Playlists and Stations.</summary>
    public const int MusicTabs = 3;

    public const int YouTubeTabs = 2;
}
