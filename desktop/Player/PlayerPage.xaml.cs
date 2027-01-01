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
using Windows.Foundation;
using Windows.System;

namespace RabbitEars.Desktop;

/// <summary>The video player: a movie, an episode or a YouTube video, full window or full screen.</summary>
public sealed partial class PlayerPage : ScreenPage
{
    private const double PreviewWidth = 260;

    private readonly SolidColorBrush tickBrush = new(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x0B, 0x0F, 0x14));
    private readonly PlayerHost host;
    private readonly Scrub scrub;
    private Uri? previewShown;

    public PlayerPage()
    {
        InitializeComponent();
        scrub = new Scrub(SeekBar, seconds => ViewModel.Seek(seconds), Scrubbed);
        host = new PlayerHost(this, PlayerSurface, Controls, FullScreenIcon, Back, () => scrub.Held);
        SeekBar.AddHandler(PointerMovedEvent, new PointerEventHandler(ShowPreview), true);
        SeekBar.PointerExited += (_, _) => Preview.Visibility = ChapterSpan.Visibility = Visibility.Collapsed;
        SeekBar.SizeChanged += (_, _) => DrawTicks();
        // The skip control keeps clear of the controls while they show.
        Controls.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
            SkipButton.Margin = new Thickness(0, 0, 20, Controls.Visibility == Visibility.Visible ? 150 : 40));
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
            case VirtualKey.Space:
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

    private void SetAside(object sender, RoutedEventArgs e) => host.SetAside();

    private void Cast(object sender, RoutedEventArgs e) => host.Cast((FrameworkElement)sender);

    private void OnBack(object sender, RoutedEventArgs e) => Back();

    /// <summary>Back, Esc and the failure's Back: while others still watch together, it asks first, Keep Watching by default.</summary>
    private async void Back()
    {
        if (await PlayerHost.ConfirmLeaveAsync(XamlRoot, ViewModel)) ViewModel.CloseCommand.Execute(null);
    }

    private void FillChapters(object sender, object e) => PlayerFlyouts.Chapters((MenuFlyout)sender, ViewModel);

    private void FillQuality(object sender, object e) => PlayerFlyouts.Quality((MenuFlyout)sender, ViewModel);

    private void FillSubtitles(object sender, object e) => PlayerFlyouts.Subtitles((MenuFlyout)sender, ViewModel);

    /// <summary>The frame, time and chapter under the pointer, over the bar where it points, and that chapter's span on the bar.</summary>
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
        PreviewTime.Text = TimeText.Clock(seconds);
        Preview.Measure(new Size(PreviewWidth, double.PositiveInfinity));
        // Clear of the chapter line above the bar when there is one.
        Canvas.SetTop(Preview, -Preview.DesiredSize.Height - (chapter is null ? 6 : 46));
        Canvas.SetLeft(Preview, Math.Max(0, Math.Min(x - PreviewWidth / 2, width - PreviewWidth)));
        Preview.Visibility = Visibility.Visible;
        ShowChapterSpan(seconds, width);
    }

    private void ShowChapterSpan(double seconds, double width)
    {
        var rows = ViewModel.ChapterRows;
        var at = rows.ToList().FindLastIndex(r => r.Start <= seconds);
        if (at < 0)
        {
            ChapterSpan.Visibility = Visibility.Collapsed;
            return;
        }
        var end = at + 1 < rows.Count ? rows[at + 1].Start : ViewModel.Duration;
        ChapterSpan.Margin = new Thickness(width * rows[at].Start / ViewModel.Duration, 0, 0, 0);
        ChapterSpan.Width = width * (end - rows[at].Start) / ViewModel.Duration;
        ChapterSpan.Visibility = Visibility.Visible;
    }
}
