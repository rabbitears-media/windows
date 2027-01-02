using RabbitEars.Core;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playback;
using RabbitEars.Ui;
using RabbitEars.Windows.Media;
using Windows.ApplicationModel;
using Windows.Graphics.Display.Core;
using Windows.Media.Playback;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>
/// A full-screen player over the shell. Before its screen appears it pauses the music and attaches
/// the platform player with the display's facts; however it is left, it ends the session, disposes
/// the player and shows the view model's notice. Its controls fade 3 s after the last press while
/// they hold nothing open, as the TV clients' do, and the first press after brings them back. B
/// closes an open list, then gives focus back to the bar, then closes the player.
/// </summary>
public abstract class PlaybackPage : ScreenPage
{
    private readonly DispatcherTimer fade = new() { Interval = TimeSpan.FromSeconds(3) };
    private MediaPlayerAdapter? adapter;
    private bool left;

    protected PlaybackPage()
    {
        fade.Tick += (_, _) => Fade();
        PreviewKeyDown += Pressed;
        // A mouse brings the controls back as a press does.
        PointerMoved += (_, _) => ShowControls();
        LosingFocus += KeepFocusOffPicture;
        Loaded += (_, _) => Anchor.Focus(FocusState.Programmatic);
        Unloaded += (_, _) => _ = LeaveAsync();
    }

    private PlaybackViewModel Playback => (PlaybackViewModel)Screen!;

    protected override bool TakesPlayKey => false;

    /// <summary>The page's MediaPlayerElement.</summary>
    protected abstract MediaPlayerElement Surface { get; }

    /// <summary>The controls that fade.</summary>
    protected abstract UIElement Controls { get; }

    /// <summary>Where focus rests while the controls are faded.</summary>
    protected abstract Control Anchor { get; }

    protected abstract bool PanelOpen { get; }

    /// <summary>Closes what is open; the control focus goes back to.</summary>
    protected abstract Control ClosePanel();

    /// <summary>The controls stay while this holds: paused, a panel open, a scrub under way.</summary>
    protected virtual bool HoldsControls => !Playback.IsPlaying || PanelOpen;

    /// <summary>A press that acts on the faded controls as well as bringing them back, as A and the skips do.</summary>
    protected virtual bool ActsWhileFaded(VirtualKey key) => false;

    protected override void Appear(ScreenViewModel screen)
    {
        Application.Current.EnteredBackground += OnBackground;
        Application.Current.LeavingBackground += OnForeground;
        fade.Start();
        _ = StartAsync();
    }

    // The music opens paused before the video's session starts, so neither ends the other.
    private async Task StartAsync()
    {
        await MusicPlayer.For(App.Session.SignedIn!).PauseAsync();
        if (left) return;
        adapter = new MediaPlayerAdapter(App.Session.SignedIn!.Server.GetBytesAsync);
        Surface.SetMediaPlayer(adapter.MediaPlayer);
        Attached(adapter.MediaPlayer);
        Playback.Attach(adapter, Facts());
        await Playback.AppearAsync();
    }

    /// <summary>The platform player, before the session starts on it.</summary>
    protected virtual void Attached(MediaPlayer player)
    {
    }

    internal static DeviceFacts Facts()
    {
        var mode = HdmiDisplayInformation.GetForCurrentView()?.GetCurrentDisplayMode();
        return mode is null
            ? new DeviceFacts(ClientName.Xbox, 1920, 1080, 60)
            : new DeviceFacts(ClientName.Xbox, (int)mode.ResolutionWidthInRawPixels, (int)mode.ResolutionHeightInRawPixels, mode.RefreshRate, mode.IsSmpte2084Supported);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _ = LeaveAsync();
    }

    // Left by the view model's own Back, LeaveAsync has already run and answers at once.
    private async Task LeaveAsync()
    {
        if (left) return;
        left = true;
        fade.Stop();
        // An element still showing a closed player takes the app down.
        Surface.SetMediaPlayer(null);
        Application.Current.EnteredBackground -= OnBackground;
        Application.Current.LeavingBackground -= OnForeground;
        if (Playback.Notice is { } notice) Toasts.Show(notice);
        await Playback.LeaveAsync();
        adapter?.Dispose();
    }

    /// <summary>Back, from the controller or the keyboard.</summary>
    internal void Back() => GoBack();

    /// <summary>B: an open list closes; focus away from the bar goes back to it; then the player closes.</summary>
    protected virtual void GoBack()
    {
        if (PanelOpen) ClosePanel().Focus(FocusState.Programmatic);
        else if (Controls.Visibility == Visibility.Visible && Anchor.FocusState == FocusState.Unfocused) Anchor.Focus(FocusState.Programmatic);
        else BackOut();
    }

    /// <summary>B with no panel open: closes the player.</summary>
    protected virtual void BackOut() => Playback.CloseCommand.Execute(null);

    private void OnBackground(object sender, EnteredBackgroundEventArgs e) =>
        _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, Playback.Suspend);

    private void OnForeground(object sender, LeavingBackgroundEventArgs e) =>
        _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, Playback.Resume);

    private void Pressed(object sender, KeyRoutedEventArgs e)
    {
        fade.Stop();
        fade.Start();
        if (Controls.Visibility != Visibility.Visible || Controls.Opacity > 0) return;
        Controls.Opacity = 1;
        // Focus rests on the anchor while faded: a move would land on a control the viewer cannot see.
        // B passes, as handling it would stop the system's Back.
        if (!ActsWhileFaded(e.Key) && e.Key is not (VirtualKey.GamepadB or VirtualKey.Escape)) e.Handled = true;
    }

    private void Fade()
    {
        if (HoldsControls) return;
        fade.Stop();
        Controls.Opacity = 0;
        if (Controls.Visibility == Visibility.Visible) Anchor.Focus(FocusState.Programmatic);
    }

    /// <summary>Brings the controls back and restarts their fade, as a press does.</summary>
    protected void ShowControls()
    {
        Controls.Opacity = 1;
        fade.Stop();
        fade.Start();
    }

    // A click on the picture would take focus off the controls, and the keys with it.
    private void KeepFocusOffPicture(UIElement sender, LosingFocusEventArgs e)
    {
        if (e.InputDevice is not (FocusInputDeviceKind.Mouse or FocusInputDeviceKind.Touch or FocusInputDeviceKind.Pen)) return;
        for (var at = e.NewFocusedElement; at is not null && at != Surface; at = VisualTreeHelper.GetParent(at))
            if (at == this) return;
        e.Cancel = true;
    }

    /// <summary>Focuses target once a binding just changed has shown it.</summary>
    protected void FocusSoon(Control target) =>
        _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => target.Focus(FocusState.Programmatic));

    /// <summary>Focuses a list's row once the list has been laid out.</summary>
    protected void FocusRow(ItemsControl list, int index) =>
        _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
        {
            // A ListView's row is its container; an ItemsControl's is the button its template makes.
            var row = list.ContainerFromIndex(index);
            var target = row as Control ?? (row is not null && VisualTreeHelper.GetChildrenCount(row) > 0 ? VisualTreeHelper.GetChild(row, 0) as Control : null);
            target?.Focus(FocusState.Programmatic);
        });

    /// <summary>LosingFocus of an open list: the D-pad cannot take focus out of it, only B or a pick closes it.</summary>
    protected static void KeepFocusIn(UIElement sender, LosingFocusEventArgs e)
    {
        if (sender.Visibility != Visibility.Visible || e.InputDevice is not (FocusInputDeviceKind.GameController or FocusInputDeviceKind.Keyboard)) return;
        for (var at = e.NewFocusedElement; at is not null; at = VisualTreeHelper.GetParent(at))
            if (at == sender) return;
        e.Cancel = true;
    }

    protected static bool IsLeft(VirtualKey key) => key is VirtualKey.Left or VirtualKey.GamepadDPadLeft or VirtualKey.GamepadLeftThumbstickLeft;

    protected static bool IsRight(VirtualKey key) => key is VirtualKey.Right or VirtualKey.GamepadDPadRight or VirtualKey.GamepadLeftThumbstickRight;

    protected static bool IsDown(VirtualKey key) => key is VirtualKey.Down or VirtualKey.GamepadDPadDown or VirtualKey.GamepadLeftThumbstickDown;

    protected static bool IsUp(VirtualKey key) => key is VirtualKey.Up or VirtualKey.GamepadDPadUp or VirtualKey.GamepadLeftThumbstickUp;

    protected static bool IsSelect(VirtualKey key) => key is VirtualKey.GamepadA or VirtualKey.Enter or VirtualKey.Space;
}
