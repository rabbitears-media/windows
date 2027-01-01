using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playback;
using RabbitEars.Ui;
using RabbitEars.Windows.Media;
using Windows.Foundation;
using Windows.Media.Casting;
using Windows.System;
using Windows.UI.Popups;
using WinRT.Interop;

namespace RabbitEars.Desktop;

/// <summary>The platform player a player view model plays on, and the device it is cast to: they move and end together.</summary>
internal sealed class PlayerOutput(MediaPlayerAdapter adapter) : IDisposable
{
    public MediaPlayerAdapter Adapter { get; } = adapter;

    public CastingConnection? Casting { get; set; }

    public void Dispose()
    {
        Casting?.Dispose();
        Casting = null;
        Adapter.Dispose();
    }
}

/// <summary>
/// What both player pages do around their view model: the music pauses, and only then does the view
/// model get the platform player on the page's surface and first appear; leaving the page ends the
/// session and releases the player, unless picture in picture has set it aside, and a player back from
/// there plays on as it was; F and Esc work the window's full screen, M mutes, Up and Down step the volume
/// and C steps the subtitles; and while the picture plays, the controls and the pointer hide after 2 s
/// without pointer movement. Minimizing the window does not pause the picture. Cast hands the platform
/// player to a device Windows' cast picker offers.
/// </summary>
internal sealed class PlayerHost
{
    private static readonly TimeSpan HideAfter = TimeSpan.FromSeconds(2);

    private readonly Page page;
    private readonly MediaPlayerElement surface;
    private readonly UIElement controls;
    private readonly FontIcon fullScreenIcon;
    private readonly Action? back;
    private readonly Func<bool>? holding;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer idle;
    private PlaybackViewModel? player;
    private PlayerOutput? output;
    private CastingDevicePicker? castPicker;
    private Point? pointer;
    private bool left;
    private bool aside;

    /// <summary>
    /// back is what Esc does in place of the view model's Back, as a player that may ask first;
    /// holding says the controls stay, as while the seek bar is held.
    /// </summary>
    public PlayerHost(Page page, MediaPlayerElement surface, UIElement controls, FontIcon fullScreenIcon, Action? back = null, Func<bool>? holding = null)
    {
        (this.page, this.surface, this.controls, this.fullScreenIcon, this.back, this.holding) =
            (page, surface, controls, fullScreenIcon, back, holding);
        idle = page.DispatcherQueue.CreateTimer();
        idle.Interval = HideAfter;
        idle.IsRepeating = false;
        idle.Tick += (_, _) => Hide();
        page.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Moved), true);
        page.Loaded += (_, _) =>
        {
            // The page takes the keys, which a hidden pane's item or the search box held.
            page.Focus(FocusState.Programmatic);
            Poke();
        };
    }

    public async Task StartAsync(PlaybackViewModel vm)
    {
        player = vm;
        // Back from picture in picture, attached and shown already.
        if (App.Window?.Shell?.TakeReturned(vm) is { } returned)
        {
            output = returned;
            surface.SetMediaPlayer(returned.Adapter.MediaPlayer);
            return;
        }
        // A song still opening opens paused, so its session never ends the video's.
        await MusicPlayer.For(App.Session.SignedIn!).PauseAsync();
        if (left) return;
        output = new PlayerOutput(new MediaPlayerAdapter(App.Session.SignedIn!.Server.GetBytesAsync));
        surface.SetMediaPlayer(output.Adapter.MediaPlayer);
        vm.Attach(output.Adapter, Display.Facts(App.Window!.AppWindow));
        await vm.AppearAsync();
    }

    /// <summary>The page is left, by the view model's own Back or any other way: every call ends the same session, unless it was set aside.</summary>
    public async Task LeaveAsync()
    {
        left = true;
        idle.Stop();
        Present(window => window.FullScreen = false);
        // Let go before the platform player closes, or moves to picture in picture's surface: an
        // element still showing a closed player takes the app down.
        surface.SetMediaPlayer(null);
        if (aside || player is not { } vm) return;
        if (vm.Notice is { Length: > 0 } notice) Toasts.Show(notice);
        await vm.LeaveAsync();
        output?.Dispose();
        output = null;
    }

    /// <summary>Picture in picture: the player plays on in a small window of its own while this one goes back and browses.</summary>
    public void SetAside()
    {
        if (left || player is not { } vm || output is not { } handed || App.Window?.Shell is not { } shell) return;
        aside = true;
        if (shell.SetAside(vm, handed)) output = null;
        else aside = false;
    }

    /// <summary>Ctrl or Alt is held: the key belongs to the window's accelerators, not the player.</summary>
    public static bool Modified => Down(VirtualKey.Control) || Down(VirtualKey.Menu);

    public static bool Down(VirtualKey modifier) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(modifier).HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>A key the page left: F, Esc, M, Up, Down and C; true when it was one.</summary>
    public bool Key(VirtualKey key)
    {
        switch (key)
        {
            case VirtualKey.M:
                player?.ToggleMuteCommand.Execute(null);
                return true;
            case VirtualKey.Up:
                player?.StepVolume(louder: true);
                return true;
            case VirtualKey.Down:
                player?.StepVolume(louder: false);
                return true;
            case VirtualKey.C:
                player?.NextSubtitlesCommand.Execute(null);
                return true;
            case VirtualKey.F:
                ToggleFullScreen();
                return true;
            case VirtualKey.Escape when App.Window is { FullScreen: true }:
                Present(window => window.FullScreen = false);
                return true;
            case VirtualKey.Escape when back is not null:
                back();
                return true;
            case VirtualKey.Escape:
                player?.CloseCommand.Execute(null);
                return true;
            default:
                return false;
        }
    }

    public void ToggleFullScreen() => Present(window => window.FullScreen = !window.FullScreen);

    /// <summary>Leaving while others still watch together asks first, Keep Watching by default; false keeps watching.</summary>
    public static async Task<bool> ConfirmLeaveAsync(XamlRoot root, PlayerViewModel vm)
    {
        if (vm.Together?.StillWatching is not { } text) return true;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Leaving the player",
            Content = text,
            CloseButtonText = "Keep Watching",
            PrimaryButtonText = "Leave Watch Together",
            SecondaryButtonText = "End for All",
            DefaultButton = ContentDialogButton.Close,
        };
        var answer = await dialog.ShowAsync();
        // End for All stops this device's sync first, so the close that follows leaves nothing more to send.
        if (answer == ContentDialogResult.Secondary) vm.Together?.EndForAllCommand.Execute(null);
        return answer != ContentDialogResult.None;
    }

    /// <summary>Opens Windows' cast picker above button; the device picked plays what the player plays.</summary>
    public void Cast(FrameworkElement button)
    {
        if (output is null || App.Window is not { } window) return;
        if (castPicker is null)
        {
            castPicker = new CastingDevicePicker();
            InitializeWithWindow.Initialize(castPicker, Win32Interop.GetWindowFromWindowId(window.AppWindow.Id));
            castPicker.Filter.SupportsVideo = true;
            // Raised off the UI thread.
            castPicker.CastingDeviceSelected += (picker, e) => page.DispatcherQueue.TryEnqueue(() => _ = CastToAsync(e.SelectedCastingDevice));
        }
        castPicker.Filter.SupportedCastingSources.Clear();
        castPicker.Filter.SupportedCastingSources.Add(output.Adapter.MediaPlayer.GetAsCastingSource());
        var at = button.TransformToVisual(null).TransformPoint(new Point(0, 0));
        castPicker.Show(new Rect(at.X, at.Y, button.ActualWidth, button.ActualHeight), Placement.Above);
    }

    private async Task CastToAsync(CastingDevice device)
    {
        if (left || output is null) return;
        output.Casting?.Dispose();
        var casting = output.Casting = device.CreateCastingConnection();
        var status = await casting.RequestStartCastingAsync(output.Adapter.MediaPlayer.GetAsCastingSource());
        if (status != CastingConnectionErrorStatus.Succeeded) Toasts.Show($"Couldn’t cast to {device.FriendlyName}.");
    }

    /// <summary>Shows the controls, which hide again once the pointer rests 2 s while the picture plays.</summary>
    public void Poke()
    {
        controls.Visibility = Visibility.Visible;
        idle.Stop();
        idle.Start();
    }

    /// <summary>Changes how the window is presented; each button then shows what it would do next.</summary>
    private void Present(Action<MainWindow> change)
    {
        if (App.Window is not { } window) return;
        change(window);
        fullScreenIcon.Glyph = window.FullScreen ? "\uE73F" : "\uE740";
    }

    // Controls appearing under a resting pointer may raise a move: only a new position counts.
    private void Moved(object sender, PointerRoutedEventArgs e)
    {
        var at = e.GetCurrentPoint(page).Position;
        if (pointer is { } last && last.X == at.X && last.Y == at.Y) return;
        pointer = at;
        Poke();
    }

    private void Hide()
    {
        if (left || player is not { IsPlaying: true } || page.XamlRoot is not { } root) return;
        // An open menu or a held seek bar holds the controls.
        if (VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Count > 0 || holding?.Invoke() == true)
        {
            idle.Start();
            return;
        }
        // Focus on a control that hides would leave the page without the keys.
        page.Focus(FocusState.Programmatic);
        controls.Visibility = Visibility.Collapsed;
        // Hidden until the pointer next moves over the window.
        SetCursor(IntPtr.Zero);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetCursor(IntPtr cursor);
}
