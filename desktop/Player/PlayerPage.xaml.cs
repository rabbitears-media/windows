using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playback;
using RabbitEars.Ui;
using Windows.System;

namespace RabbitEars.Desktop;

/// <summary>The video player: a movie, an episode or a YouTube video, full window or full screen.</summary>
public sealed partial class PlayerPage : ScreenPage
{
    private const double PreviewWidth = 192;

    private readonly SolidColorBrush tickBrush = new(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x0B, 0x0F, 0x14));
    private readonly PlayerHost host;
    private readonly Scrub scrub;
    private Uri? previewShown;

    public PlayerPage()
    {
        InitializeComponent();
        scrub = new Scrub(SeekBar, seconds => ViewModel.Seek(seconds), Scrubbed);
        host = new PlayerHost(this, PlayerSurface, Controls, FullScreenIcon, PictureIcon, Back, () => scrub.Held);
        SeekBar.AddHandler(PointerMovedEvent, new PointerEventHandler(ShowPreview), true);
        SeekBar.PointerExited += (_, _) => Preview.Visibility = Visibility.Collapsed;
        SeekBar.SizeChanged += (_, _) => DrawTicks();
    }

    public PlayerViewModel ViewModel => (PlayerViewModel)Screen!;

    protected override void Appear(ScreenViewModel screen)
    {
        ViewModel.PropertyChanged += Follow;
        ViewModel.ChapterRows.CollectionChanged += OnChapters;
        _ = host.StartAsync(ViewModel);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= Follow;
        ViewModel.ChapterRows.CollectionChanged -= OnChapters;
        _ = host.LeaveAsync();
        base.OnNavigatedFrom(e);
    }

    private void Follow(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerViewModel.Position) or nameof(PlayerViewModel.Duration))
            scrub.Follow(ViewModel.Position, ViewModel.Duration);
        if (e.PropertyName == nameof(PlayerViewModel.Duration)) DrawTicks();
    }

    private void Scrubbed(double? seconds)
    {
        ViewModel.Scrub(seconds);
        host.Poke();
    }

    private void OnChapters(object? sender, NotifyCollectionChangedEventArgs e) => DrawTicks();

    /// <summary>A notch on the seek bar where each chapter after the first starts.</summary>
    private void DrawTicks()
    {
        ChapterTicks.Children.Clear();
        var (width, duration) = (SeekBar.ActualWidth, ViewModel.Duration);
        if (duration <= 0 || width <= 0) return;
        foreach (var row in ViewModel.ChapterRows.Where(r => r.Start > 0 && r.Start < duration))
        {
            var tick = new Microsoft.UI.Xaml.Shapes.Rectangle { Width = 3, Height = 6, Fill = tickBrush };
            Canvas.SetLeft(tick, width * row.Start / duration - 1.5);
            ChapterTicks.Children.Add(tick);
        }
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        host.Poke();
        if (PlayerHost.Modified) return;
        var shift = PlayerHost.Down(VirtualKey.Shift);
        switch (e.Key)
        {
            case VirtualKey.Space or VirtualKey.K:
                ViewModel.TogglePlayCommand.Execute(null);
                e.Handled = true;
                break;
            case VirtualKey.Left when shift:
                ViewModel.PreviousChapterCommand.Execute(null);
                e.Handled = true;
                break;
            case VirtualKey.Right when shift:
                ViewModel.NextChapterCommand.Execute(null);
                e.Handled = true;
                break;
            case VirtualKey.Left:
                ViewModel.SkipBackCommand.Execute(null);
                e.Handled = true;
                break;
            case VirtualKey.Right:
                ViewModel.SkipForwardCommand.Execute(null);
                e.Handled = true;
                break;
            case VirtualKey.S when ViewModel.SkipLabel is not null:
                ViewModel.SkipSegmentCommand.Execute(null);
                e.Handled = true;
                break;
            default:
                e.Handled = host.Key(e.Key);
                break;
        }
    }

    private void PreviousChapter(object sender, RoutedEventArgs e) => ViewModel.PreviousChapterCommand.Execute(null);

    private void NextChapter(object sender, RoutedEventArgs e) => ViewModel.NextChapterCommand.Execute(null);

    private void ToggleFullScreen(object sender, RoutedEventArgs e) => host.ToggleFullScreen();

    private void TogglePictureInPicture(object sender, RoutedEventArgs e) => host.TogglePictureInPicture();

    private void Cast(object sender, RoutedEventArgs e) => host.Cast((FrameworkElement)sender);

    private void OnBack(object sender, RoutedEventArgs e) => Back();

    /// <summary>Back, Esc and the failure's Back: while others still watch together, it asks first, Keep Watching by default.</summary>
    private async void Back()
    {
        if (ViewModel.Together?.StillWatching is not { } text)
        {
            ViewModel.CloseCommand.Execute(null);
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Leaving the player",
            Content = text,
            CloseButtonText = "Keep Watching",
            PrimaryButtonText = "Leave Watch Together",
            SecondaryButtonText = "End for All",
            DefaultButton = ContentDialogButton.Close,
        };
        var answer = await dialog.ShowAsync();
        // End for All stops this device's sync first, so the close that follows leaves nothing more to send.
        if (answer == ContentDialogResult.Secondary) ViewModel.Together?.EndForAllCommand.Execute(null);
        if (answer != ContentDialogResult.None) ViewModel.CloseCommand.Execute(null);
    }

    private void SeekToChapter(object sender, ItemClickEventArgs e)
    {
        ChapterFlyout.Hide();
        ViewModel.SeekToChapterCommand.Execute(e.ClickedItem);
    }

    private void SelectQuality(object sender, ItemClickEventArgs e)
    {
        QualityFlyout.Hide();
        ViewModel.SelectQualityCommand.Execute(e.ClickedItem);
    }

    private void SelectAudio(object sender, ItemClickEventArgs e)
    {
        AudioFlyout.Hide();
        ViewModel.SelectAudioCommand.Execute(e.ClickedItem);
    }

    private void SelectSubtitles(object sender, ItemClickEventArgs e)
    {
        SubtitleFlyout.Hide();
        ViewModel.SelectSubtitlesCommand.Execute(e.ClickedItem);
    }

    /// <summary>The frame, chapter and time under the pointer, over the bar where it points.</summary>
    private void ShowPreview(object sender, PointerRoutedEventArgs e)
    {
        var width = SeekBar.ActualWidth;
        if (ViewModel.Duration <= 0 || width <= 0) return;
        var x = Math.Min(Math.Max(e.GetCurrentPoint(SeekBar).Position.X, 0), width);
        var seconds = x / width * ViewModel.Duration;
        var frame = ViewModel.PreviewFrame(seconds);
        if (frame != previewShown)
        {
            previewShown = frame;
            PreviewImage.Source = frame is null ? null : new BitmapImage(frame);
        }
        PreviewImage.Visibility = frame is null ? Visibility.Collapsed : Visibility.Visible;
        var chapter = ViewModel.PreviewChapter(seconds);
        PreviewChapter.Text = chapter ?? "";
        PreviewChapter.Visibility = Show.Text(chapter);
        PreviewTime.Text = TimeText.Clock(seconds);
        Canvas.SetLeft(Preview, Math.Max(0, Math.Min(x - PreviewWidth / 2, width - PreviewWidth)));
        Preview.Visibility = Visibility.Visible;
    }
}
