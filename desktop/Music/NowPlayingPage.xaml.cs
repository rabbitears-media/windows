using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core.Music;
using RabbitEars.Ui;
using Windows.ApplicationModel.DataTransfer;

namespace RabbitEars.Desktop;

public sealed partial class NowPlayingPage : ScreenPage
{
    private readonly Scrub scrub;
    private int dragFrom = -1;

    public NowPlayingPage()
    {
        InitializeComponent();
        scrub = new Scrub(SeekBar, seconds => ViewModel.Player.Seek(seconds));
    }

    public NowPlayingViewModel ViewModel => (NowPlayingViewModel)Screen!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.Player.PropertyChanged += Follow;
        scrub.Follow(ViewModel.Player.Position, ViewModel.Player.Duration);
        Tuned();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.Player.PropertyChanged -= Follow;
        base.OnNavigatedFrom(e);
    }

    private void Follow(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MusicPlayer.Position) or nameof(MusicPlayer.Duration))
            scrub.Follow(ViewModel.Player.Position, ViewModel.Player.Duration);
        else if (e.PropertyName == nameof(MusicPlayer.Tuned)) Tuned();
    }

    // A station's songs are the station's to order: no jumping to one, dragging or removing.
    private void Tuned()
    {
        var own = !ViewModel.Player.Tuned;
        QueueList.IsItemClickEnabled = QueueList.CanDragItems = QueueList.CanReorderItems = own;
    }

    private void FlipArt(object sender, TappedRoutedEventArgs e) => ViewModel.ToggleDetailsCommand.Execute(null);

    private void Jump(object sender, ItemClickEventArgs e) => ViewModel.Player.JumpCommand.Execute(((QueueRow)e.ClickedItem).Id);

    private void Remove(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is QueueRow row) ViewModel.Player.RemoveFromUpNext(row.Id);
    }

    private void Reordering(object sender, DragItemsStartingEventArgs e) =>
        dragFrom = e.Items.Count == 1 && e.Items[0] is QueueRow row ? ViewModel.Player.UpNext.IndexOf(row) : -1;

    // The list has moved the row within Up next already; the queue follows it there.
    private void Reordered(ListViewBase sender, DragItemsCompletedEventArgs e)
    {
        var from = dragFrom;
        dragFrom = -1;
        if (e.DropResult != DataPackageOperation.Move || from < 0 || e.Items.Count != 1 || e.Items[0] is not QueueRow row) return;
        var to = ViewModel.Player.UpNext.IndexOf(row);
        if (to >= 0 && to != from) ViewModel.Player.MoveUpNext(from, to);
    }
}
