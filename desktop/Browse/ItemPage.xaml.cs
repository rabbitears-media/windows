using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Api.Models;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using RabbitEars.Core.Together;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class ItemPage : ScreenPage
{
    private static readonly Brush Green = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0x5B, 0xD4, 0x7A));

    public ItemPage()
    {
        InitializeComponent();
    }

    public ItemViewModel ViewModel => (ItemViewModel)Screen!;

    /// <summary>Watch Together on what Play plays: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
    public TitleTogether Together { get; private set; } = null!;

    protected override void Appear(ScreenViewModel screen)
    {
        if (App.Window is { } window) ViewModel.Attach(DeviceSnapshot.For(App.Session.SignedIn!, Display.Facts(window.AppWindow)));
        Together = TitleTogether.For(App.Session.SignedIn!, ViewModel);
        _ = Together.AppearAsync();
        base.Appear(screen);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Together.Disappear();
        Together.Dispose();
    }

    // A movie's and a show's art is a poster, an episode's its still.
    public double PosterWidth(DetailKind kind) => kind switch { DetailKind.Episode => 320, DetailKind.Season => 160, _ => 170 };

    public double PosterHeight(DetailKind kind) => kind switch { DetailKind.Episode => 180, DetailKind.Season => 240, _ => 255 };

    public Visibility ShowResume(double percent) => Show.If(percent > 0);

    public string StarGlyph(bool favorite) => favorite ? "\uE735" : "\uE734";

    public Brush StarBrush(bool favorite) => (Brush)Application.Current.Resources[favorite ? "GoldBrush" : "TextBrush"];

    public string PlayabilityGlyph(bool direct) => direct ? "\uEC61" : "\uE945";

    public Brush PlayabilityBrush(bool direct) => direct ? Green : (Brush)Application.Current.Resources["GoldBrush"];

    /// <summary>The episode Play starts reads in gold, the others in the text color.</summary>
    public static Brush Tint(bool current) => (Brush)Application.Current.Resources[current ? "GoldBrush" : "TextBrush"];

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void OpenLink(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Route route) Navigator?.Go(route);
    }

    private void OpenEpisode(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EpisodeRow row) Navigator?.Go(row.Route);
    }

    private void OpenNeighbor(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EpisodeRow row) ViewModel.ReplaceWithRowCommand.Execute(row);
    }

    // Start over and Dismiss hide while watching together, as Play plays for every member.
    private void OpenMore(object sender, RoutedEventArgs e) =>
        _ = AddMenu.ShowMoreAsync(this, (FrameworkElement)sender, new ItemRoute(ViewModel.ItemId), Together.CanOpen, ViewModel.CanStartOver && !Together.InSync, Take);

    /// <summary>More's rows this page runs itself: in the edition chosen here, and Watch Together on what Play plays.</summary>
    private bool Take(MenuEntry entry)
    {
        switch (entry.Action)
        {
            case MenuAction.StartOver:
                ViewModel.StartOverCommand.Execute(null);
                return true;
            case MenuAction.Dismiss or MenuAction.DismissRun:
                ViewModel.DismissCommand.Execute(null);
                return true;
            case MenuAction.WatchTogether:
                Together.OpenCommand.Execute(null);
                return true;
            case MenuAction.For when entry.Checked is { } choice:
                ViewModel.SetForCommand.Execute(choice);
                return true;
            case MenuAction.Download:
                DownloadMenu.Choose(this, Keeps);
                return true;
            case MenuAction.AddToPlaylist:
                _ = AddToPlaylist();
                return true;
            case MenuAction.AddToStation:
                _ = AddToStation();
                return true;
            default:
                return false;
        }
    }

    private KeepTarget Keeps => new(KeepScope.Item, ViewModel.ItemId, ViewModel.Title, false, EditionId: PickedEdition);

    private async Task AddToPlaylist()
    {
        var dialog = new AddToPlaylistDialog(new AddToPlaylistViewModel(App.Session.SignedIn!, AddKind, ViewModel.ItemId, null, PickedEdition))
        {
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
    }

    private async Task AddToStation()
    {
        var dialog = new AddToStationDialog(new AddToStationViewModel(App.Session.SignedIn!, AddKind, ViewModel.ItemId, null, PickedEdition))
        {
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
    }

    private PlaylistKind AddKind => ViewModel.Kind == DetailKind.Movie ? PlaylistKind.Movies : PlaylistKind.Tv;

    private Guid? PickedEdition => ViewModel.HasEditions ? ViewModel.SelectedEdition?.Id : null;
}
