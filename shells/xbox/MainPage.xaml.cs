using System;
using System.Diagnostics;
using System.IO;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.ApplicationModel;
using Windows.Data.Json;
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
    /// network through the shell (contract: src/shared/platform/host.ts).
    /// </summary>
    public sealed partial class MainPage : Page
    {
        private const string Host = "app.rabbit-ears.internal";
        internal const string Origin = "http://" + Host;
        private const string StartUri = Origin + "/xbox.html";

        private readonly FetchBridge bridge = new FetchBridge();
        private readonly DisplayRequest display = new DisplayRequest();
        private bool awake;
        private WebView2 view;

        public MainPage()
        {
            InitializeComponent();

            // The page keeps its own TV-safe margins.
            ApplicationView.GetForCurrentView().SetDesiredBoundsMode(ApplicationViewBoundsMode.UseCoreWindow);
            SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            Start();
        }

        private async void Start()
        {
            view = new WebView2 { Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x1C, 0x1C, 0x1E)) };
            await view.EnsureCoreWebView2Async();
            var core = view.CoreWebView2;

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
            // A page whose renderer died or hung (out of memory, say) starts over rather than sit
            // blank. A dead browser process closes its WebView2 for good, so a new one takes its place.
            core.ProcessFailed += (s, e) =>
            {
                switch (e.ProcessFailedKind)
                {
                    case CoreWebView2ProcessFailedKind.RenderProcessExited:
                    case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                        s.Reload();
                        break;
                    case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                        Start();
                        break;
                }
            };

            // Focusable only once its core exists.
            Content = view;
            view.Focus(FocusState.Programmatic);
            core.Navigate(StartUri);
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
                        var reply = await bridge.Fetch(message);
                        sender.PostWebMessageAsJson(reply.Stringify());
                        break;
                    case "exit":
                        Application.Current.Exit();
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

        // B on the controller; the page dedupes it against the Escape key it also sees.
        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            e.Handled = true;
            view?.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"back\"}");
        }
    }
}
