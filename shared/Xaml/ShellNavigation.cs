#if UWP
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
#else
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
#endif
using RabbitEars.Core;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;
using RabbitEars.Core.Shell;

namespace RabbitEars.Ui;

/// <summary>
/// Shows each route the signed-in shell is asked for in its content frame: the route's view model
/// as the parameter of the app's page for it. <see cref="History"/> keeps the pages gone back and
/// forward over; the frame keeps none, and a view model is disposed once no page reaches it.
/// </summary>
public sealed class ShellNavigation
{
    private readonly Frame frame;
    private readonly SignedIn signedIn;
    private readonly Func<Route, Type> pageFor;
    private ScreenViewModel? shown;

    public ShellNavigation(Frame frame, AppSession session, Func<Route, Type> pageFor)
    {
        (this.frame, this.pageFor) = (frame, pageFor);
        signedIn = session.SignedIn ?? throw new InvalidOperationException("No profile is browsing.");
        History = new ShellHistory(route => Screens.Create(route, session));
        Music = new MusicSession(signedIn, session.Client);
        frame.Navigated += HandNavigator;
        signedIn.Navigator.Requested += Go;
        signedIn.Navigator.ReplaceRequested += Replace;
        signedIn.Navigator.BackRequested += CloseShown;
    }

    public ShellHistory History { get; }

    public Route? Current => History.Current?.Route;

    public bool CanGoBack => History.CanGoBack;

    /// <summary>The profile's music player, which outlives every screen but the shell.</summary>
    public MusicSession Music { get; }

    /// <summary>After every change of the history, shown or not.</summary>
    public event Action? Changed;

    private void HandNavigator(object sender, NavigationEventArgs e)
    {
        if (e.Content is ScreenPage page) page.Navigator = signedIn.Navigator;
    }

    public void Go(Route route) => Display(History.Go(route));

    /// <summary>Shows route in place of the page in view.</summary>
    public void Replace(Route route) => Display(History.Replace(route));

    /// <summary>Shows a section as it was left; the section in view goes back to its first page.</summary>
    public void Show(Route section) => Display(History.Show(section));

    /// <summary>Shows route with nothing to go back to, disposing what the history held.</summary>
    public void Start(Route route) => Display(History.Start(route));

    public void Back() => Display(History.Back());

    public void Forward() => Display(History.Forward());

    // A view model asking to go back is done with its page, which is not gone forward to.
    private void CloseShown() => Display(History.Close());

    /// <summary>Sets the player in view aside for picture in picture: it plays on, and its own close ends it there, not the page in view.</summary>
    public void SetAside()
    {
        var dropped = History.SetAside();
        if (History.Aside?.Screen is PlaybackViewModel player)
        {
            player.CloseAside = () =>
            {
                if (History.Aside?.Screen == player) EndAside();
            };
        }
        Display(dropped);
    }

    /// <summary>Shows the player set aside again over the page in view, where its close goes back.</summary>
    public void Return()
    {
        if (History.Aside?.Screen is PlaybackViewModel player) player.CloseAside = null;
        Display(History.Return());
    }

    /// <summary>Ends the player set aside, as its window closes.</summary>
    public void EndAside() => Display(History.EndAside());

    /// <summary>Stops following the navigator, disposes every screen, the player set aside among them, and ends the music, as at sign-out or a change of profile.</summary>
    public void Close()
    {
        signedIn.Navigator.Requested -= Go;
        signedIn.Navigator.ReplaceRequested -= Replace;
        signedIn.Navigator.BackRequested -= CloseShown;
        frame.Navigated -= HandNavigator;
        foreach (var screen in History.Clear()) screen.Dispose();
        shown = null;
        frame.Content = null;
        _ = Music.CloseAsync();
    }

    // The page left hides its view model before any of those dropped is disposed.
    private void Display(IReadOnlyList<ScreenViewModel> dropped)
    {
        if (History.Current is { } visit && !ReferenceEquals(visit.Screen, shown))
        {
            shown = visit.Screen;
            frame.Navigate(pageFor(visit.Route), visit.Screen);
            frame.BackStack.Clear();
        }
        foreach (var screen in dropped) screen.Dispose();
        Changed?.Invoke();
    }
}
