using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Stations;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class HomePage : ScreenPage
{
    public HomePage()
    {
        InitializeComponent();
    }

    public HomeViewModel ViewModel => (HomeViewModel)Screen!;

    /// <summary>The hero is 560 wide beside Also in progress, as on the Mac, and fills the row alone.</summary>
    public static double HeroWidth(int alsoInProgress) => alsoInProgress > 0 ? 560 : double.PositiveInfinity;

    public static Visibility Plain(string key, object? stations) => Show.If(stations is null && !BrowseLook.PlaysOnClick(key));

    public static Visibility Plays(string key) => Show.If(BrowseLook.PlaysOnClick(key));

    public static double OnNowWidth(bool music) => music ? 126 : 224;

    /// <summary>The nth of a station tile's caption lines ("On now: X", then "Next: Y at 4:00 PM"); "" past the last.</summary>
    public static string Line(string? subtitle, int n) => subtitle?.Split('\n').ElementAtOrDefault(n) ?? "";

    public static Visibility Lined(string? subtitle, int n) => Show.Text(Line(subtitle, n));

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void PlayCard(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Card card) ViewModel.PlayCommand.Execute(card);
    }

    private void OpenShelfCard(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not Card card) return;
        if (BrowseLook.PlaysOnClick((sender as FrameworkElement)?.Tag as string)) ViewModel.PlayCommand.Execute(card);
        else Navigator?.Go(card.Route);
    }

    private void TuneIn(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StationTile tile) Navigator?.Go(tile.Card.Route);
    }

    private void OpenStation(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is StationTile tile) Navigator?.Go(new StationRoute(tile.Id));
    }

    private void SeeAll(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Route route) Navigator?.Go(route);
    }

    private void HeroMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        if (ViewModel.Hero is { } hero) AddMenu.Open(this, (FrameworkElement)sender, hero, e);
    }

    private void PlayedCardMenu(UIElement sender, ContextRequestedEventArgs e) => DetailsMenu((ListViewBase)sender, e);

    private void ShelfCardMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        if (BrowseLook.PlaysOnClick((sender as FrameworkElement)?.Tag as string)) DetailsMenu((ListViewBase)sender, e);
    }

    // A click on these cards plays them, so their menu leads with Go to details.
    private void DetailsMenu(ListViewBase list, ContextRequestedEventArgs e)
    {
        if (ItemUnder.Of(list, e.OriginalSource) is Card card && list.ContainerFromItem(card) is FrameworkElement container)
            AddMenu.Open(this, container, card, e, card.Route);
    }
}
