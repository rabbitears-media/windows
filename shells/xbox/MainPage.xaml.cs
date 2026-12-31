using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Security.ExchangeActiveSyncProvisioning;
using Windows.System.Display;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace RabbitEars.Xbox
{
    /// <summary>
    /// One full-screen WebView2 showing the bundled page, which reaches the
    /// server's API through the shell (contract: src/shared/platform/host.ts).
    /// </summary>
    public sealed partial class MainPage : Page
    {
        private const string Host = "app.rabbit-ears.internal";
        internal const string Origin = "http://" + Host;
        private const string StartUri = Origin + "/xbox.html";

        private readonly FetchBridge bridge = new FetchBridge();
        private readonly DisplayRequest display = new DisplayRequest();
        private bool awake;
        // Whether the page has nothing for B to close, as the page last said; B is then the system's.
        private bool root;
        private WebView2 view;

        // When the page last had to start over; a fourth time within five minutes ends the attempts.
        private readonly Queue<DateTime> recoveries = new Queue<DateTime>();
        private int unresponsive;
        private DateTime lastUnresponsive;
        private bool failed;
        private TaskCompletionSource<bool> browserExited = new TaskCompletionSource<bool>();

        // The signed-in server and the device's token, as the page last named them; none after sign-out.
        private Uri imageServer;
        private string imageToken;

        public MainPage()
        {
            InitializeComponent();

            // The page keeps its own TV-safe margins.
            ApplicationView.GetForCurrentView().SetDesiredBoundsMode(ApplicationViewBoundsMode.UseCoreWindow);
            SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            Application.Current.Suspending += OnSuspending;
            Start();
        }

        // Stops the page's timers and its renderer's work while the app is suspended. The WebView
        // resumes by itself once it shows again.
        private async void OnSuspending(object sender, SuspendingEventArgs e)
        {
            var deferral = e.SuspendingOperation.GetDeferral();
            try
            {
                var core = view?.CoreWebView2;
                if (core != null && !failed) await core.TrySuspendAsync();
            }
            catch (Exception ex)
            {
                // ERROR_INVALID_STATE while the WebView still counts as visible: it then runs on.
                Debug.WriteLine("WebView2 did not suspend: " + ex);
            }
            finally
            {
                deferral.Complete();
            }
        }

        private async void Start()
        {
            try
            {
                await StartWebView();
            }
            catch (Exception e)
            {
                // Most often the WebView2 Runtime is missing or broken.
                Debug.WriteLine("WebView2 failed to start: " + e);
                ShowFailure();
            }
        }

        private async Task StartWebView()
        {
            view = new WebView2 { Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x1C, 0x1C, 0x1E)) };
            await view.EnsureCoreWebView2Async();
            var core = view.CoreWebView2;
            var exited = new TaskCompletionSource<bool>();
            core.Environment.BrowserProcessExited += (s, e) => exited.TrySetResult(true);
            browserExited = exited;

            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            // The page is the app's own; SmartScreen checks only cost time.
            core.Settings.IsReputationCheckingRequired = false;
#if !DEBUG
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
#endif

            core.SetVirtualHostNameToFolderMapping(
                Host,
                Path.Combine(Package.Current.InstalledLocation.Path, "web"),
                CoreWebView2HostResourceAccessKind.Allow);

            // The page stays on its own origin, in one window, with no device permissions.
            core.NavigationStarting += (s, e) => e.Cancel = !IsOwn(e.Uri);
            core.FrameNavigationStarting += (s, e) => e.Cancel = !IsOwn(e.Uri);
            core.NewWindowRequested += (s, e) => e.Handled = true;
            core.PermissionRequested += (s, e) => e.State = CoreWebView2PermissionState.Deny;
            core.WebMessageReceived += OnWebMessageReceived;
            core.ProcessFailed += OnProcessFailed;
            // The server is not known yet, and a filter added once the page has loaded may not apply to it.
            core.AddWebResourceRequestedFilter(
                "*", CoreWebView2WebResourceContext.Image, CoreWebView2WebResourceRequestSourceKinds.Document);
            core.WebResourceRequested += OnImageRequested;
            // The console's name, which the server shows for this device (contract: src/shared/platform/host.ts).
            var name = JsonValue.CreateStringValue(new EasClientDeviceInformation().FriendlyName ?? "");
            await core.AddScriptToExecuteOnDocumentCreatedAsync(
                "globalThis.rabbitEarsDeviceName = " + name.Stringify() + ";");

            // Focusable only once its core exists.
            Content = view;
            view.Focus(FocusState.Programmatic);
            core.Navigate(StartUri);
        }

        // A renderer that died (out of memory, say) or stays hung reloads the page rather than leave
        // it blank. A dead browser process closes its WebView2 for good, so a new one takes its place.
        private void OnProcessFailed(CoreWebView2 core, CoreWebView2ProcessFailedEventArgs e)
        {
            if (failed) return;
            switch (e.ProcessFailedKind)
            {
                case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                    if (StillHung() && MayRecover()) core.Reload();
                    break;
                case CoreWebView2ProcessFailedKind.RenderProcessExited:
                    if (MayRecover()) core.Reload();
                    break;
                case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                    if (MayRecover()) Restart();
                    break;
            }
        }

        // Reports repeat every few seconds while the page stays hung; one alone is a stall that passes.
        private bool StillHung()
        {
            var now = DateTime.UtcNow;
            unresponsive = now - lastUnresponsive < TimeSpan.FromSeconds(30) ? unresponsive + 1 : 1;
            lastUnresponsive = now;
            if (unresponsive < 2) return false;
            unresponsive = 0;
            return true;
        }

        private bool MayRecover()
        {
            var now = DateTime.UtcNow;
            while (recoveries.Count > 0 && now - recoveries.Peek() > TimeSpan.FromMinutes(5))
                recoveries.Dequeue();
            recoveries.Enqueue(now);
            if (recoveries.Count <= 3) return true;
            ShowFailure();
            return false;
        }

        private async void Restart()
        {
            // A new browser process cannot start until the old one has let go of the profile folder.
            await Task.WhenAny(browserExited.Task, Task.Delay(TimeSpan.FromSeconds(10)));
            Start();
        }

        private void ShowFailure()
        {
            failed = true;
            if (awake) display.RequestRelease();
            awake = false;
            Content = new TextBlock
            {
                Text = "Rabbit Ears stopped working. Press B to close it, then open it again.",
                Foreground = new SolidColorBrush(Colors.White),
                FontSize = 32,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(96),
            };
        }

        private static bool IsOwn(string uri) =>
            uri.StartsWith(Origin + "/", StringComparison.OrdinalIgnoreCase);

        private async void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            if (!IsOwn(args.Source)) return;
            JsonObject message;
            if (!JsonObject.TryParse(args.WebMessageAsJson, out message)) return;
            try
            {
                switch (message.GetNamedString("type", ""))
                {
                    case "fetch":
                        // Off the UI thread, where Fetch's awaits would otherwise encode the whole answer.
                        var reply = await Task.Run(async () => (await bridge.Fetch(message)).Stringify());
                        sender.PostWebMessageAsJson(reply);
                        break;
                    case "server":
                        // Cleared first, so a message that fails to parse leaves no token behind.
                        imageToken = null;
                        if (message.ContainsKey("token"))
                        {
                            imageServer = new Uri(message.GetNamedString("origin"));
                            imageToken = message.GetNamedString("token");
                        }
                        break;
                    case "root":
                        root = message.GetNamedBoolean("on", false);
                        break;
                    // Video plays in the page, where the system cannot see it; without this the TV dims.
                    case "awake":
                        var on = message.GetNamedBoolean("on", false);
                        if (on == awake) break;
                        if (on) display.RequestActive();
                        else display.RequestRelease();
                        awake = on;
                        break;
                }
            }
            catch (Exception e)
            {
                // A message the contract does not describe, or a page already gone.
                Debug.WriteLine("Web message failed: " + e);
            }
        }

        // The server answers its images only to the device's token, which an <img> cannot send. Setting
        // no Response keeps the request on the WebView's own network stack and HTTP cache.
        private void OnImageRequested(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs args)
        {
            if (imageToken == null
                || !Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out var uri)
                || Uri.Compare(uri, imageServer, UriComponents.SchemeAndServer, UriFormat.Unescaped,
                    StringComparison.OrdinalIgnoreCase) != 0)
                return;
            args.Request.Headers.SetHeader("Authorization", "Bearer " + imageToken);
        }

        // B on the controller; the page dedupes it against the Escape key it also sees. Unhandled, at
        // the page's root, the system takes it and suspends the app, as the Home button does.
        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            if (failed)
            {
                e.Handled = true;
                Application.Current.Exit();
                return;
            }
            e.Handled = !root;
            if (!e.Handled) return;
            try
            {
                view?.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"back\"}");
            }
            catch (Exception ex)
            {
                // The page is gone, as while a failed browser process is replaced.
                Debug.WriteLine("Back not passed on: " + ex);
            }
        }
    }
}
