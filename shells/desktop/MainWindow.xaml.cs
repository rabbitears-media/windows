using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.ApplicationModel;
using Windows.Graphics;
using Windows.Storage;
using Windows.System;

namespace RabbitEars;

public sealed partial class MainWindow : Window
{
    private const string Host = "app.rabbit-ears.internal";

    // http, not https: an https page could not load the server's plain-http media on the LAN.
    private const string Origin = "http://" + Host + "/";

    // The origin counts as secure, for the APIs only secure contexts get. Hardware media
    // keys and the System Media Transport Controls follow the page's media session; that
    // is Chromium's default on Windows, named here so a changed default cannot drop it.
    // AudioVideoTracks exposes the audioTracks the page picks a direct-played file's audio with.
    private const string BrowserArguments =
        "--unsafely-treat-insecure-origin-as-secure=http://" + Host
        + " --enable-features=HardwareMediaKeyHandling"
        + " --enable-blink-features=AudioVideoTracks";

    // The names WebView2 gives the commands of a text field's own menu.
    private static readonly HashSet<string> EditingCommands =
        ["undo", "redo", "cut", "copy", "paste", "selectAll"];

    private const int SwRestore = 9;
    private const int MinimumWidth = 960;
    private const int MinimumHeight = 600;

    private readonly OverlappedPresenter presenter;
    private readonly WindowPlacement placement;

    // When the page last had to start over; a fourth time within five minutes ends the attempts.
    private readonly Queue<DateTime> recoveries = new();
    private int unresponsive;
    private DateTime lastUnresponsive;
    private bool failed;
    private TaskCompletionSource browserExited = new();
    private bool minimized;

    // The page has been asked to finish before the window closes; the window is closing for good.
    private bool askedToClose;
    private bool leaving;

    // The signed-in server and the device's token, as the page last named them; none after sign-out.
    private Uri? imageServer;
    private string? imageToken;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Rabbit Ears";
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        presenter = (OverlappedPresenter)AppWindow.Presenter;
        var scale = ApplyMinimumSize();
        placement = new WindowPlacement(AppWindow, presenter);
        if (!placement.Restore())
            CenterOnPrimaryDisplay(scale);
        // Restoring may have moved the window to a display of another scale.
        ApplyMinimumSize();
        AppWindow.Closing += OnClosing;
        AppWindow.Changed += (_, _) =>
        {
            HideWhileMinimized();
            ApplyMinimumSize();
        };

        // Mica shows through until the page paints.
        WebView.DefaultBackgroundColor = Colors.Transparent;
        _ = StartAsync();
    }

    // The presenter's minimum is in physical pixels and does not follow the window to a display of
    // another scale, so it is set again whenever the window changes, which includes a move between displays.
    private double ApplyMinimumSize()
    {
        var scale = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;
        var width = (int)(MinimumWidth * scale);
        var height = (int)(MinimumHeight * scale);
        if (presenter.PreferredMinimumWidth != width)
            presenter.PreferredMinimumWidth = width;
        if (presenter.PreferredMinimumHeight != height)
            presenter.PreferredMinimumHeight = height;
        return scale;
    }

    // A minimized window, full-screen or not, is restored, as Activate alone leaves it minimized.
    public void BringToFront()
    {
        var hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        if (IsIconic(hwnd))
            ShowWindow(hwnd, SwRestore);
        Activate();
    }

    private async Task StartAsync()
    {
        try
        {
            await StartWebViewAsync();
        }
        catch (Exception e)
        {
            // Most often the WebView2 Runtime is missing or broken.
            Failure.Text = $"Rabbit Ears could not start its web view.\n\n{e.Message}";
            Failure.Visibility = Visibility.Visible;
        }
    }

    // The WebView2 control leaves the WebView visible in a minimized window, so the page would never
    // be hidden and its video would go on rendering. Collapsed, the control marks it hidden. Minimized
    // is the window's own state: a full-screen window's presenter has none.
    private void HideWhileMinimized()
    {
        var now = IsIconic(Win32Interop.GetWindowFromWindowId(AppWindow.Id));
        if (now == minimized || failed)
            return;
        minimized = now;
        WebView.Visibility = now ? Visibility.Collapsed : Visibility.Visible;
        if (!now)
            WebView.Focus(FocusState.Programmatic);
    }

    // The app exits with its window, cutting off any request the bridge still has out. The first close
    // waits for the page to finish, as an open player ends its session, and the page answers with exit;
    // a second close, or a page that does not answer in time, closes it anyway.
    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs e)
    {
        if (!askedToClose && !leaving && !failed && WebView.CoreWebView2 is { } core)
        {
            try
            {
                core.PostWebMessageAsJson("{\"type\":\"closing\"}");
                askedToClose = true;
                e.Cancel = true;
                _ = LeaveSoonAsync();
                return;
            }
            catch (Exception)
            {
                // The page is gone, as while a failed browser process is replaced; nothing waits.
            }
        }
        leaving = true;
        placement.Save();
    }

    private async Task LeaveSoonAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(3));
        Leave();
    }

    // Window.Close destroys the window without raising AppWindow.Closing.
    private void Leave()
    {
        if (leaving)
            return;
        leaving = true;
        placement.Save();
        Close();
    }

    private void CenterOnPrimaryDisplay(double scale)
    {
        var area = DisplayArea.Primary.WorkArea;
        var width = Math.Min((int)(1280 * scale), area.Width);
        var height = Math.Min((int)(800 * scale), area.Height);
        AppWindow.MoveAndResize(
            new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height)
        );
    }

    private async Task StartWebViewAsync()
    {
        var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = BrowserArguments };
        var environment = await CoreWebView2Environment.CreateWithOptionsAsync(
            null,
            Path.Combine(ApplicationData.Current.LocalFolder.Path, "WebView2"),
            options
        );
        var exited = new TaskCompletionSource();
        environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
        browserExited = exited;
        await WebView.EnsureCoreWebView2Async(environment);
        var core = WebView.CoreWebView2;

        core.Settings.IsStatusBarEnabled = false;
        // Ctrl+wheel zoom relayouts the page with no Ctrl+0 to undo it while browser keys are off. Windows'
        // text size, which the WebView2 control renders the page by, and pinch zoom still enlarge it.
        core.Settings.IsZoomControlEnabled = false;
#if !DEBUG
        core.Settings.AreDevToolsEnabled = false;
        core.ContextMenuRequested += KeepEditingMenu;
        // Ctrl+R, F5 and the like reach the page, which keeps its own shortcuts, and no further.
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
#endif
        core.SetVirtualHostNameToFolderMapping(
            Host,
            Path.Combine(Package.Current.InstalledLocation.Path, "web"),
            CoreWebView2HostResourceAccessKind.Allow
        );

        core.NavigationStarting += (_, e) =>
        {
            if (e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase))
                return;
            e.Cancel = true;
            OpenInBrowser(e.Uri);
        };
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            OpenInBrowser(e.Uri);
        };
        core.ContainsFullScreenElementChanged += (_, _) => SetFullScreen(core.ContainsFullScreenElement);
        core.WebMessageReceived += OnWebMessage;
        core.ProcessFailed += OnProcessFailed;
        // The server is not known yet, and a filter added once the page has loaded may not apply to it.
        core.AddWebResourceRequestedFilter(
            "*",
            CoreWebView2WebResourceContext.Image,
            CoreWebView2WebResourceRequestSourceKinds.Document
        );
        core.WebResourceRequested += OnImageRequested;
        // The name the server shows for this device, as Settings shows it (contract:
        // src/shared/platform/host.ts).
        await core.AddScriptToExecuteOnDocumentCreatedAsync(
            "globalThis.rabbitEarsDeviceName = " + JsonSerializer.Serialize(Dns.GetHostName()) + ";"
        );

        // A replacement after a crash gets no activation to give it the keyboard.
        WebView.Focus(FocusState.Programmatic);
        core.Navigate(Origin + "desktop.html");
    }

    // A renderer that died (out of memory, say) or stays hung reloads the page rather than leave
    // it blank. A dead browser process closes its WebView2 for good, so a new one takes its place.
    private void OnProcessFailed(CoreWebView2 core, CoreWebView2ProcessFailedEventArgs e)
    {
        if (failed)
            return;
        switch (e.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                if (StillHung() && MayRecover())
                    core.Reload();
                break;
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
                if (MayRecover())
                    core.Reload();
                break;
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                if (MayRecover())
                    _ = ReplaceWebViewAsync();
                break;
        }
    }

    // Reports repeat every few seconds while the page stays hung; one alone is a stall that passes.
    private bool StillHung()
    {
        var now = DateTime.UtcNow;
        unresponsive = now - lastUnresponsive < TimeSpan.FromSeconds(30) ? unresponsive + 1 : 1;
        lastUnresponsive = now;
        if (unresponsive < 2)
            return false;
        unresponsive = 0;
        return true;
    }

    private bool MayRecover()
    {
        var now = DateTime.UtcNow;
        while (recoveries.Count > 0 && now - recoveries.Peek() > TimeSpan.FromMinutes(5))
            recoveries.Dequeue();
        recoveries.Enqueue(now);
        if (recoveries.Count <= 3)
            return true;
        failed = true;
        WebView.Close();
        WebView.Visibility = Visibility.Collapsed;
        SetFullScreen(false);
        Failure.Text = "Rabbit Ears stopped working. Close it and open it again.";
        Failure.Visibility = Visibility.Visible;
        return false;
    }

    private async Task ReplaceWebViewAsync()
    {
        // A new browser process cannot start until the old one has let go of the profile folder.
        await Task.WhenAny(browserExited.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        var panel = (Panel)WebView.Parent;
        var view = new WebView2 { DefaultBackgroundColor = Colors.Transparent };
        Grid.SetRow(view, Grid.GetRow(WebView));
        panel.Children[panel.Children.IndexOf(WebView)] = view;
        WebView = view;
        SetFullScreen(false);
        await StartAsync();
    }

    private async void OnWebMessage(CoreWebView2 core, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith(Origin, StringComparison.OrdinalIgnoreCase))
            return;
        Bridge.FetchRequest request;
        try
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var type = message.RootElement.GetProperty("type").GetString();
            if (type == "exit")
            {
                Leave();
                return;
            }
            if (type == "server")
            {
                // Cleared first, so a message that fails to parse leaves no token behind.
                imageToken = null;
                if (message.RootElement.TryGetProperty("token", out var token))
                {
                    imageServer = new Uri(message.RootElement.GetProperty("origin").GetString()!);
                    imageToken = token.GetString();
                }
                return;
            }
            if (type != "fetch")
                return;
            request = Bridge.ParseFetch(message.RootElement);
        }
        catch (Exception)
        {
            // A message host.ts does not define; nothing on the page awaits it.
            return;
        }
        // Off the UI thread, where FetchAsync's awaits would otherwise encode the whole answer.
        var reply = await Task.Run(() => Bridge.FetchAsync(request));
        try
        {
            core.PostWebMessageAsJson(reply);
        }
        catch (Exception)
        {
            // The page closed while the request was out; no one is left to answer.
        }
    }

    // The server answers its images only to the device's token, which an <img> cannot send. Setting
    // no Response keeps the request on the WebView's own network stack and HTTP cache.
    private void OnImageRequested(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (
            imageToken is null
            || !Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)
            || Uri.Compare(
                uri,
                imageServer,
                UriComponents.SchemeAndServer,
                UriFormat.Unescaped,
                StringComparison.OrdinalIgnoreCase
            ) != 0
        )
            return;
        e.Request.Headers.SetHeader("Authorization", "Bearer " + imageToken);
    }

    // A right-click opens a menu only on a text field or a selection, and then only its editing commands.
    private static void KeepEditingMenu(CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        if (!e.ContextMenuTarget.IsEditable && !e.ContextMenuTarget.HasSelection)
        {
            e.Handled = true;
            return;
        }
        var items = e.MenuItems;
        for (var i = items.Count - 1; i >= 0; i--)
            if (!EditingCommands.Contains(items[i].Name))
                items.RemoveAt(i);
    }

    private void SetFullScreen(bool fullScreen)
    {
        AppTitleBar.Visibility = fullScreen ? Visibility.Collapsed : Visibility.Visible;
        if (fullScreen)
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        else
            AppWindow.SetPresenter(presenter);
    }

    private static void OpenInBrowser(string uri)
    {
        if (
            Uri.TryCreate(uri, UriKind.Absolute, out var target)
            && (target.Scheme == Uri.UriSchemeHttp || target.Scheme == Uri.UriSchemeHttps)
        )
            _ = Launcher.LaunchUriAsync(target);
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hwnd, int command);
}
