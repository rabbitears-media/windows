using RabbitEars.Core.Music;
using RabbitEars.Ui;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace RabbitEars.Xbox;

/// <summary>Now Playing: the song, its transport, shuffle and repeat, and Up next; Menu on a song moves or removes it.</summary>
public sealed partial class NowPlayingPage : ScreenPage
{
    // The song Menu was pressed on, which the menu's items act on.
    private QueueRow? menuRow;

    public NowPlayingPage()
    {
        InitializeComponent();
        Loaded += (_, _) => PlayPause.Focus(FocusState.Programmatic);
    }

    public NowPlayingViewModel ViewModel => (NowPlayingViewModel)Screen!;

    private void OnJump(object sender, ItemClickEventArgs e) => ViewModel.Player.JumpCommand.Execute(((QueueRow)e.ClickedItem).Id);

    private void OnMenuOpening(object? sender, object e) =>
        menuRow = FocusManager.GetFocusedElement() is ListViewItem { Content: QueueRow row } ? row : null;

    private void OnMoveUp(object sender, RoutedEventArgs e) => Move(-1);

    private void OnMoveDown(object sender, RoutedEventArgs e) => Move(1);

    private void Move(int by)
    {
        if (menuRow is not null && ViewModel.Player.UpNext.IndexOf(menuRow) is var at and >= 0) ViewModel.Player.MoveUpNext(at, at + by);
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (menuRow is not null) ViewModel.Player.RemoveFromUpNext(menuRow.Id);
    }
}
