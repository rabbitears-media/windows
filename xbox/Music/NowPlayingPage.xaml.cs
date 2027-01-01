using System.ComponentModel;
using RabbitEars.Core.Music;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;

namespace RabbitEars.Xbox;

/// <summary>
/// Now Playing: the song, its controls and Up next, whose songs are played or removed with Menu, with no reordering; Select
/// on the art turns it to the file's details. A tuned station has only Stop and a read-only Up next.
/// </summary>
public sealed partial class NowPlayingPage : ScreenPage
{
    private readonly FlyoutBase? removeMenu;

    // The song Menu was pressed on, which the menu's item acts on.
    private QueueRow? menuRow;

    public NowPlayingPage()
    {
        InitializeComponent();
        removeMenu = QueueList.ContextFlyout;
        Loaded += (_, _) =>
        {
            ViewModel.Player.PropertyChanged += OnPlayerChanged;
            Tuned();
            FocusFirst();
        };
        Unloaded += (_, _) => ViewModel.Player.PropertyChanged -= OnPlayerChanged;
    }

    public NowPlayingViewModel ViewModel => (NowPlayingViewModel)Screen!;

    private void FocusFirst() => (ViewModel.Player.Tuned ? Stop : PlayPause).Focus(FocusState.Programmatic);

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MusicPlayer.Tuned))
        {
            Tuned();
            FocusFirst();
        }
        // Stopping, or the queue running out, leaves nothing to show; a failure stays for its alert.
        else if (e.PropertyName == nameof(MusicPlayer.Showing) && !ViewModel.Player.Showing && ViewModel.Player.Alert is null)
            App.Session.SignedIn!.Navigator.Back();
    }

    // A station's songs are the station's to order: no jumping to one or removing.
    private void Tuned()
    {
        var own = !ViewModel.Player.Tuned;
        QueueList.IsItemClickEnabled = own;
        QueueList.ContextFlyout = own ? removeMenu : null;
    }

    private void OnJump(object sender, ItemClickEventArgs e) => ViewModel.Player.JumpCommand.Execute(((QueueRow)e.ClickedItem).Id);

    private void OnMenuOpening(object? sender, object e) =>
        menuRow = FocusManager.GetFocusedElement() is ListViewItem { Content: QueueRow row } ? row : null;

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (menuRow is not null) ViewModel.Player.RemoveFromUpNext(menuRow.Id);
    }
}
