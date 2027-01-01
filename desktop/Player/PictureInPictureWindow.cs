using System.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.System.Power;
using RabbitEars.Core.Playback;
using RabbitEars.Ui;
using Windows.System;

namespace RabbitEars.Desktop;

/// <summary>
/// Picture in picture: a player set aside plays on in a small window Windows keeps above every other,
/// its compact overlay, while the main window browses. Back to window (or Esc) shows the player there
/// again; closing this window is the player's Back, and closing the main window closes it. Its buttons
/// show while the pointer is over it or the keys reach them; Space or K plays and pauses a video. A
/// station tunes in again as the PC wakes, as on its page.
/// </summary>
internal sealed class PictureInPictureWindow
{
    private readonly Window window = new();
    private readonly MediaPlayerElement surface = new();
    private readonly StackPanel buttons = new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 4,
        Margin = new Thickness(8),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Opacity = 0,
    };
    private readonly Button? playButton;
    private readonly FontIcon playIcon = Icon("\uE768");
    private readonly PlayerOutput output;
    private readonly Action close;
    private bool ended;

    /// <param name="back">Back to window.</param>
    /// <param name="close">This window closes, or asks to while others still watch together.</param>
    public PictureInPictureWindow(PlaybackViewModel player, PlayerOutput output, Action back, Action close)
    {
        (Player, this.output, this.close) = (player, output, close);
        surface.SetMediaPlayer(output.Adapter.MediaPlayer);
        buttons.Children.Add(Labeled(Icon("\uE944"), "Back to window", back));
        if (player is PlayerViewModel video)
        {
            playButton = Labeled(playIcon, "", () => video.TogglePlayCommand.Execute(null));
            buttons.Children.Add(playButton);
        }
        var root = new Grid { Background = new SolidColorBrush(Colors.Black), Children = { surface, buttons } };
        root.PointerEntered += (_, _) => buttons.Opacity = 1;
        root.PointerExited += (_, _) => buttons.Opacity = 0;
        buttons.GotFocus += (_, e) =>
        {
            if (e.OriginalSource is Control { FocusState: FocusState.Keyboard }) buttons.Opacity = 1;
        };
        root.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape) back();
            else if (e.Key is VirtualKey.Space or VirtualKey.K && player is PlayerViewModel v) v.TogglePlayCommand.Execute(null);
            else return;
            e.Handled = true;
        };
        window.Content = root;
        window.Title = player.Title;
        ShowPlaying();
        player.PropertyChanged += Follow;
        PowerManager.SystemSuspendStatusChanged += OnPower;
        window.AppWindow.SetPresenter(AppWindowPresenterKind.CompactOverlay);
        // The window stays while the person answers whether to leave a Watch Together others still watch.
        window.AppWindow.Closing += (_, e) =>
        {
            if (ended || player is not PlayerViewModel { Together.StillWatching: not null }) return;
            e.Cancel = true;
            close();
        };
        window.Closed += (_, _) =>
        {
            Shut = true;
            if (!ended) close();
        };
        App.Window!.Closed += OnMainClosed;
        window.Activate();
    }

    public PlaybackViewModel Player { get; }

    /// <summary>The window has closed: nothing can be asked in it.</summary>
    public bool Shut { get; private set; }

    /// <summary>Back to window: this window goes, handing back the platform player as it plays, for the player page.</summary>
    public PlayerOutput Release()
    {
        Close();
        return output;
    }

    /// <summary>The player set aside has ended: this window goes, and the platform player once the session has ended.</summary>
    public async Task EndAsync()
    {
        Close();
        if (Player.Notice is { Length: > 0 } notice) Toasts.Show(notice);
        await Player.LeaveAsync();
        output.Dispose();
    }

    private void Close()
    {
        ended = true;
        Player.PropertyChanged -= Follow;
        PowerManager.SystemSuspendStatusChanged -= OnPower;
        App.Window!.Closed -= OnMainClosed;
        if (Shut) return;
        surface.SetMediaPlayer(null);
        window.Close();
    }

    // The app is closing: the player ends here, leaving the closing window's pages alone.
    private void OnMainClosed(object sender, WindowEventArgs args) => _ = EndAsync();

    // Every wake raises AutoResume, one the user woke also ManualResume after it: only the first retunes.
    private void OnPower(object? sender, object e)
    {
        if (PowerManager.SystemSuspendStatus == SystemSuspendStatus.AutoResume && Player is StationPlayerViewModel station)
            window.DispatcherQueue.TryEnqueue(station.Resume);
    }

    private void Follow(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlaybackViewModel.Title)) window.Title = Player.Title;
        else if (e.PropertyName == nameof(PlaybackViewModel.IsPlaying)) ShowPlaying();
    }

    private void ShowPlaying()
    {
        if (playButton is null) return;
        playIcon.Glyph = PlayerLook.PlayGlyph(Player.IsPlaying);
        AutomationProperties.SetName(playButton, PlayerLook.PlayName(Player.IsPlaying));
        ToolTipService.SetToolTip(playButton, PlayerLook.PlayName(Player.IsPlaying));
    }

    private static FontIcon Icon(string glyph) => new() { FontFamily = (FontFamily)Application.Current.Resources["IconFont"], Glyph = glyph };

    private static Button Labeled(FontIcon icon, string name, Action click)
    {
        var button = new Button
        {
            Content = icon,
            Padding = new Thickness(10),
            MinWidth = 44,
            MinHeight = 44,
            Background = new SolidColorBrush(ColorHelper.FromArgb(0x99, 0, 0, 0)),
            BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => click();
        return button;
    }
}
