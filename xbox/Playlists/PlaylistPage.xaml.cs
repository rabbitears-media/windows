using System.ComponentModel;
using RabbitEars.Core;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Together;
using RabbitEars.Ui;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>
/// A playlist: Play or Resume, Shuffle and its place, then its entries. A opens an entry; the Menu
/// button on an entry plays from it and, where the profile may edit, moves or removes it.
/// </summary>
public sealed partial class PlaylistPage : ScreenPage
{
    public PlaylistPage()
    {
        InitializeComponent();
    }

    public PlaylistViewModel ViewModel => (PlaylistViewModel)Screen!;

    /// <summary>Watch Together on the row Play plays: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
    public TitleTogether Together { get; private set; } = null!;

    protected override void Appear(ScreenViewModel screen)
    {
        Together = TitleTogether.For(App.Session.SignedIn!, ViewModel, () => ViewModel.PlayItemId);
        Together.PropertyChanged += OnTogether;
        _ = Together.AppearAsync();
        base.Appear(screen);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Together.PropertyChanged -= OnTogether;
        Together.Disappear();
        Together.Dispose();
    }

    // The lobby takes the actions' place with the focus, and gives both back.
    private void OnTogether(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TitleTogether.InLobby)) return;
        Control target = Together.InLobby ? LobbyPlay : PlayButton;
        _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => target.Focus(FocusState.Programmatic));
    }

    private void OnAddToPlaylist(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Adds is { } adds) AddMenu.AddToPlaylist(this, adds);
    }

    private void OnAddToStation(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Adds is { } adds) AddMenu.AddToStation(this, adds);
    }

    private void OnEntry(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EntryRow row) ViewModel.OpenCommand.Execute(row);
    }

    private void OnEntryMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        var list = (ListViewBase)sender;
        if (ItemUnder.Of(list, e.OriginalSource) is not EntryRow row || list.ContainerFromItem(row) is not FrameworkElement container) return;
        var menu = new MenuFlyout();
        Add(menu, "Play from here", () => ViewModel.PlayEntryCommand.Execute(row));
        if (ViewModel.CanEditEntries)
        {
            var index = ViewModel.Entries.IndexOf(row);
            if (index > 0) Add(menu, "Move up", () => _ = ViewModel.MoveEntryAsync(row, index - 1));
            if (index >= 0 && index < ViewModel.Entries.Count - 1) Add(menu, "Move down", () => _ = ViewModel.MoveEntryAsync(row, index + 1));
            Add(menu, "Remove", () => ViewModel.RemoveEntryCommand.Execute(row));
        }
        menu.ShowAt(container);
        e.Handled = true;
    }

    private static void Add(MenuFlyout menu, string text, Action act)
    {
        var item = new MenuFlyoutItem { Text = text, FontSize = 28 };
        item.Click += (_, _) => act();
        menu.Items.Add(item);
    }
}
